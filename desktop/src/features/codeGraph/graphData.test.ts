import { describe, expect, it } from 'vitest';
import { makeGraph, makeGraphEdge, makeGraphNode } from '../../test/factories';
import { describeNode, layerName, mergeGraphs, nodeTitle, parseGraph, relationsOf, truncationNotes } from './graphData';

describe('parseGraph', () => {
  it('reads the graph a code_graph tool call carries', () => {
    const graph = parseGraph(JSON.stringify(makeGraph()));

    expect(graph?.query).toBe('payment');
    expect(graph?.layers.map((l) => l.id)).toEqual(['ui', 'api', 'application', 'infrastructure']);
    expect(graph?.layersInferred).toBe(true);
  });

  it.each([
    undefined,
    null,
    '',
    'not json',
    '42',
    '{"layers":"x"}',
    '{"layers":[{"id":1}],"edges":[]}',
    '{"layers":[]}'
  ])('returns null for %j', (text) => {
    expect(parseGraph(text)).toBeNull();
  });

  it('fills in what an older or partial payload leaves out', () => {
    const graph = parseGraph('{"layers":[],"edges":[]}');

    expect(graph).toMatchObject({
      query: '',
      indexed: true,
      unindexedRoots: [],
      truncated: { nodes: false, depth: false, seeds: false }
    });
  });
});

describe('mergeGraphs', () => {
  it('adds the neighbours of an expanded node to their layers, without duplicates', () => {
    const base = makeGraph();
    const repository = 'api:src/repositories/PaymentRepository.ts';
    const added = makeGraphNode('api:src/repositories/Db.ts', { depth: 1 });
    const model = makeGraphNode('api:src/models/Payment.ts', { depth: 1, seed: true });
    const expansion = makeGraph({
      query: repository,
      layers: [
        { id: 'domain', label: 'Domain', nodes: [model] },
        {
          id: 'infrastructure',
          label: 'Infrastructure',
          nodes: [makeGraphNode(repository, { depth: 0, seed: true }), added]
        }
      ],
      edges: [makeGraphEdge(repository, added.id), makeGraphEdge(repository, model.id), base.edges[2]]
    });

    const merged = mergeGraphs(base, expansion);

    // The new layer takes its place in the fixed order; the known file is not repeated.
    expect(merged.layers.map((l) => l.id)).toEqual(['ui', 'api', 'application', 'domain', 'infrastructure']);
    expect(merged.layers[4].nodes.map((n) => n.id)).toEqual([repository, added.id]);
    expect(merged.edges).toHaveLength(base.edges.length + 2);
    // Depth counts from the original starting points; an expanded-in file is never a starting point.
    expect(merged.layers[4].nodes[1]).toMatchObject({ depth: 2, seed: false });
    expect(merged.layers[3].nodes[0]).toMatchObject({ id: model.id, seed: false });
    expect(merged.query).toBe('payment');
    // The inputs are left as they were.
    expect(base.layers[3].nodes).toHaveLength(1);
  });
});

describe('texts', () => {
  it('names layers in Turkish and falls back to the backend label', () => {
    expect(layerName({ id: 'ui', label: 'UI' })).toBe('Arayüz (UI)');
    expect(layerName({ id: 'plugins', label: 'Plugins' })).toBe('Plugins');
  });

  it('describes a node for assistive technology', () => {
    const node = makeGraphNode('api:src/services/PaymentService.ts', { line: 4 });
    expect(describeNode(node, { id: 'application', label: 'Application' })).toBe(
      'class PaymentService, Uygulama (Application) katmanı, src/services/PaymentService.ts:4'
    );
    expect(nodeTitle({ ...node, symbol: null })).toBe('PaymentService.ts');
  });

  it('lists what each file uses and what uses it', () => {
    const relations = relationsOf(makeGraph());
    const service = relations.get('api:src/services/PaymentService.ts')!;

    expect(service.uses.map((e) => e.to)).toEqual(['api:src/repositories/PaymentRepository.ts']);
    expect(service.usedBy.map((e) => e.from)).toEqual([
      'api:src/controllers/PaymentController.ts',
      'mobil:src/screens/CheckoutScreen.tsx'
    ]);
  });

  it('says in words what a truncated graph leaves out', () => {
    expect(truncationNotes(makeGraph())).toEqual([]);
    const notes = truncationNotes(makeGraph({ truncated: { nodes: true, depth: true, seeds: true }, maxNodes: 40 }));
    expect(notes).toHaveLength(3);
    expect(notes[1]).toContain('Düğüm sınırına (40) ulaşıldı');
  });
});
