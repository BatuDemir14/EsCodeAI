import { describe, expect, it } from 'vitest';
import { makeGraph, makeGraphNode, makeLargeGraph } from '../../test/factories';
import { fitLabel, fitView, layoutGraph, MAX_SCALE, MIN_SCALE, NODE_HEIGHT, NODE_WIDTH, zoomAt } from './layout';

describe('layoutGraph', () => {
  it('puts each layer in its own band, left to right in the given order', () => {
    const layout = layoutGraph(makeGraph());

    expect(layout.bands.map((b) => b.layer.id)).toEqual(['ui', 'api', 'application', 'infrastructure']);
    const xs = layout.bands.map((b) => b.x);
    expect([...xs].sort((a, b) => a - b)).toEqual(xs);
    expect(new Set(xs).size).toBe(4);
    // Every band has the same height, and every node lies inside its band.
    expect(new Set(layout.bands.map((b) => b.height)).size).toBe(1);
    for (const placed of layout.nodes) {
      const band = layout.bands.find((b) => b.layer.id === placed.layer.id)!;
      expect(placed.x).toBeGreaterThanOrEqual(band.x);
      expect(placed.x + NODE_WIDTH).toBeLessThanOrEqual(band.x + band.width);
      expect(placed.y + NODE_HEIGHT).toBeLessThanOrEqual(band.y + band.height);
    }
    expect(layout.width).toBe(layout.bands[3].x + layout.bands[3].width);
  });

  it('draws one curve per edge, from the using file towards the used one', () => {
    const graph = makeGraph();
    const layout = layoutGraph(graph);

    expect(layout.edges).toHaveLength(graph.edges.length);
    const controller = layout.nodes.find((n) => n.node.id === 'api:src/controllers/PaymentController.ts')!;
    const service = layout.nodes.find((n) => n.node.id === 'api:src/services/PaymentService.ts')!;
    const edge = layout.edges.find((e) => e.edge.from === controller.node.id)!;
    // Left to right: leaves the right side of the controller, arrives at the left side of the service.
    expect(edge.path.startsWith(`M ${controller.x + NODE_WIDTH} ${controller.y + NODE_HEIGHT / 2} C`)).toBe(true);
    expect(edge.path.endsWith(`${service.x} ${service.y + NODE_HEIGHT / 2}`)).toBe(true);
  });

  it('continues a long layer in a second column and stacks files without overlap', () => {
    const nodes = Array.from({ length: 30 }, (_, i) => makeGraphNode(`api:src/services/S${i}.ts`));
    const layout = layoutGraph(makeGraph({ layers: [{ id: 'application', label: 'Application', nodes }], edges: [] }));

    const columns = new Set(layout.nodes.map((n) => n.x));
    expect(columns.size).toBe(3);
    const cells = new Set(layout.nodes.map((n) => `${n.x}:${n.y}`));
    expect(cells.size).toBe(30);
    expect(layout.bands[0].width).toBeGreaterThan(3 * NODE_WIDTH);
  });

  it('skips edges whose ends are not in the graph and empty layers', () => {
    const graph = makeGraph();
    graph.layers.push({ id: 'tests', label: 'Tests', nodes: [] });
    graph.edges.push({
      from: 'api:gone.ts',
      to: 'api:src/services/PaymentService.ts',
      kind: 'calls',
      crossRoot: false,
      target: 'x',
      line: 1
    });

    const layout = layoutGraph(graph);

    expect(layout.bands).toHaveLength(4);
    expect(layout.edges).toHaveLength(3);
  });

  it('is deterministic and lays out 300 files with 600 edges quickly', () => {
    const graph = makeLargeGraph(300);
    layoutGraph(graph);

    const started = performance.now();
    const layout = layoutGraph(graph);
    const elapsed = performance.now() - started;

    expect(layout.nodes).toHaveLength(300);
    expect(layout.edges).toHaveLength(600);
    expect(JSON.stringify(layoutGraph(graph))).toBe(JSON.stringify(layout));
    console.info(`[code-graph] layout of 300 nodes / 600 edges: ${elapsed.toFixed(2)} ms`);
    // One frame is 16 ms; the layout runs once per graph, not per frame.
    expect(elapsed).toBeLessThan(200);
  });
});

describe('view helpers', () => {
  it('fits the whole graph into the viewport without enlarging it', () => {
    expect(fitView({ width: 2000, height: 500 }, 1000, 600).scale).toBeCloseTo((1000 - 32) / 2000);
    expect(fitView({ width: 200, height: 100 }, 1000, 600)).toEqual({ scale: 1, x: 400, y: 16 });
    expect(fitView({ width: 0, height: 0 }, 1000, 600)).toEqual({ x: 0, y: 0, scale: 1 });
    expect(fitView({ width: 100_000, height: 100 }, 500, 300).scale).toBe(MIN_SCALE);
  });

  it('zooms around a point and stays within the limits', () => {
    const zoomed = zoomAt({ x: 0, y: 0, scale: 1 }, 2, 100, 50);
    expect(zoomed).toEqual({ scale: 2, x: -100, y: -50 });
    expect(zoomAt({ x: 0, y: 0, scale: 2.9 }, 4, 0, 0).scale).toBe(MAX_SCALE);
    expect(zoomAt({ x: 0, y: 0, scale: 0.21 }, 0.1, 0, 0).scale).toBe(MIN_SCALE);
  });

  it('shortens labels, keeping the end of a path', () => {
    expect(fitLabel('PaymentService', 20)).toBe('PaymentService');
    expect(fitLabel('AVeryLongDeclarationNameIndeed', 10)).toBe('AVeryLong…');
    expect(fitLabel('src/services/payments/PaymentService.ts', 19, true)).toBe('…/PaymentService.ts');
  });
});
