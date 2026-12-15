import type { CodeGraph, CodeGraphEdge, CodeGraphLayer, CodeGraphNode } from './types';

export const NODE_WIDTH = 188;
export const NODE_HEIGHT = 38;
const NODE_GAP_X = 14;
const NODE_GAP_Y = 9;
const BAND_PADDING = 12;
const BAND_HEADER = 30;
const BAND_GAP = 44;
/** A layer with more files than this continues in a second column of the same band. */
const MAX_ROWS = 14;

export interface PlacedNode {
  node: CodeGraphNode;
  layer: CodeGraphLayer;
  x: number;
  y: number;
}

export interface PlacedBand {
  layer: CodeGraphLayer;
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface PlacedEdge {
  edge: CodeGraphEdge;
  /** SVG path from the using file to the used file. */
  path: string;
}

export interface GraphLayout {
  bands: PlacedBand[];
  nodes: PlacedNode[];
  edges: PlacedEdge[];
  width: number;
  height: number;
}

/**
 * Layered layout: one vertical band per layer, left to right in the backend's layer order, the files of a
 * layer stacked top to bottom (starting points first, the backend's order otherwise). Edges are curves
 * between the facing sides of two files. Pure and deterministic: the same graph gives the same picture.
 */
export function layoutGraph(graph: CodeGraph): GraphLayout {
  const bands: PlacedBand[] = [];
  const nodes: PlacedNode[] = [];
  const byId = new Map<string, PlacedNode>();
  let x = 0;
  let height = 0;

  for (const layer of graph.layers) {
    if (layer.nodes.length === 0) continue;
    const columns = Math.ceil(layer.nodes.length / MAX_ROWS);
    const rows = Math.min(layer.nodes.length, MAX_ROWS);
    const width = columns * NODE_WIDTH + (columns - 1) * NODE_GAP_X + 2 * BAND_PADDING;
    const bandHeight = BAND_HEADER + rows * NODE_HEIGHT + (rows - 1) * NODE_GAP_Y + 2 * BAND_PADDING;
    bands.push({ layer, x, y: 0, width, height: bandHeight });

    layer.nodes.forEach((node, index) => {
      const placed: PlacedNode = {
        node,
        layer,
        x: x + BAND_PADDING + Math.floor(index / MAX_ROWS) * (NODE_WIDTH + NODE_GAP_X),
        y: BAND_HEADER + BAND_PADDING + (index % MAX_ROWS) * (NODE_HEIGHT + NODE_GAP_Y)
      };
      nodes.push(placed);
      byId.set(node.id, placed);
    });

    x += width + BAND_GAP;
    height = Math.max(height, bandHeight);
  }

  for (const band of bands) band.height = height;

  const edges: PlacedEdge[] = [];
  for (const edge of graph.edges) {
    const from = byId.get(edge.from);
    const to = byId.get(edge.to);
    if (from && to) edges.push({ edge, path: edgePath(from, to) });
  }

  return { bands, nodes, edges, width: Math.max(0, x - BAND_GAP), height };
}

function edgePath(from: PlacedNode, to: PlacedNode): string {
  const fromY = from.y + NODE_HEIGHT / 2;
  const toY = to.y + NODE_HEIGHT / 2;
  if (from.x === to.x) {
    // Same column: leave and enter on the right side, bulging out so the curve is visible.
    const side = from.x + NODE_WIDTH;
    const bulge = 26 + Math.min(40, Math.abs(toY - fromY) / 6);
    return `M ${side} ${fromY} C ${side + bulge} ${fromY}, ${side + bulge} ${toY}, ${side} ${toY}`;
  }

  const leftToRight = to.x > from.x;
  const startX = leftToRight ? from.x + NODE_WIDTH : from.x;
  const endX = leftToRight ? to.x : to.x + NODE_WIDTH;
  const bend = Math.max(30, Math.abs(endX - startX) / 2) * (leftToRight ? 1 : -1);
  return `M ${startX} ${fromY} C ${startX + bend} ${fromY}, ${endX - bend} ${toY}, ${endX} ${toY}`;
}

/** Cuts a label to what fits in a node, keeping the end of a path (the file name) visible. */
export function fitLabel(text: string, maxChars: number, keepEnd = false): string {
  if (text.length <= maxChars) return text;
  return keepEnd ? `…${text.slice(text.length - maxChars + 1)}` : `${text.slice(0, maxChars - 1)}…`;
}

export interface ViewTransform {
  x: number;
  y: number;
  scale: number;
}

export const MIN_SCALE = 0.2;
export const MAX_SCALE = 3;

/** Zooms by `factor` keeping the point (`cx`, `cy`) of the viewport where it is. */
export function zoomAt(view: ViewTransform, factor: number, cx: number, cy: number): ViewTransform {
  const scale = Math.min(MAX_SCALE, Math.max(MIN_SCALE, view.scale * factor));
  const ratio = scale / view.scale;
  return { scale, x: cx - (cx - view.x) * ratio, y: cy - (cy - view.y) * ratio };
}

/** The transform that shows the whole graph inside a viewport, never enlarging it beyond 1:1. */
export function fitView(
  layout: Pick<GraphLayout, 'width' | 'height'>,
  viewportWidth: number,
  viewportHeight: number
): ViewTransform {
  if (layout.width <= 0 || layout.height <= 0 || viewportWidth <= 0 || viewportHeight <= 0) {
    return { x: 0, y: 0, scale: 1 };
  }
  const margin = 16;
  const scale = Math.min(
    1,
    Math.max(
      MIN_SCALE,
      Math.min((viewportWidth - 2 * margin) / layout.width, (viewportHeight - 2 * margin) / layout.height)
    )
  );
  return { scale, x: Math.max(margin, (viewportWidth - layout.width * scale) / 2), y: margin };
}
