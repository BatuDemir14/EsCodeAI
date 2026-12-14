# Code graph (workspace index, layers, `code_graph`)

Issue #37. Builds on the per-folder code index of issue #10.

## Storage: one index per folder, one graph per workspace

- Each root folder keeps its own SQLite file `<data>/index/<hash of the real path>.db` (schema unchanged, version 1).
- A workspace's graph is the union of the indexes of its roots. Edges between roots are **not stored**: they are
  resolved when a query runs (`WorkspaceGraphBuilder`), so they can never be stale and nothing has to be rebuilt
  when a root is added to or removed from a workspace.
- A folder that is a root of two workspaces has one index, shared. Each workspace sees it under its own root name.
  Deleting the index deletes it for the folder, so both workspaces show the root as not indexed until it is built again.
- Indexes created before this change are used as they are; there is no migration step.
- A plain folder (no stored workspace) works the same way: it is a workspace with one root.
- Incremental updates, deletion and the background worker are unchanged and stay per folder.

## The query

`ICodeIndexService.QueryGraph(roots, CodeGraphQuery)`, `GET /api/index/graph`, and the agent tool `code_graph`.

- **Nodes are files.** A node carries the declaration it stands for (the one that matched, else the file's first
  type), its kind and line.
- **Start**: a free text (`query`) or one file (`nodeId = rootName:path`). The text is split into words (at most 6,
  2+ characters); a file matches a word through a declaration name or its path, by case-insensitive substring,
  as typed. Turkish case pairs (`i/İ`, `ı/I`) are tried; there is no stemming, no translation and no model call.
  Files matching the most words win; at most 8 files are starting points.
- **Walk**: breadth-first along edges in both directions (or only `dependencies` / `dependents`), `depth` 1-4
  (default 2), at most `maxNodes` files (default 60, limit 300; the agent tool: default 40, limit 80). When the
  limit is reached every expanded file still gets its turn (links are taken in rounds).
- **Edges** in the result are all resolvable edges between the files of the result, one per (from, to, kind).
- **Truncation flags**: `nodes` (limit reached), `depth` (last level not expanded), `seeds` (more files matched).
- The result is deterministic: fixed layer order, nodes by (depth, root, path), edges by (from, to, kind).

### What is heuristic

The index stores names, not compiler-resolved symbols. A used name is linked to a file when:

1. the file declares that name at top level, in the same language family (TypeScript and JavaScript are one family);
2. the using file does not declare the name itself;
3. declarations in the using file's own root win; other roots are considered only when there is none (a cross-root edge);
4. at most 3 files qualify, otherwise the name is dropped as ambiguous.

Cross-root resolution covers:

| Case | How |
| --- | --- |
| Relative script import leaving the root (`../../api/src/x`) | path on disk, matched against the other roots' folders |
| Package import (`@shop/api`, `@shop/api/sub/path`) | the root whose root-level `package.json` has that `name`; entry from `types`/`module`/`main` (a `dist`/`lib`/`build`/`out` entry is mapped to `src`), else `index`, `src/index`, `src/main`; sub paths below the root or its `src` |
| Python module import no file of its own root answers | path suffix in the other roots |
| C# (and any other) type or function name declared only in another root | the name rule above |

Not covered: `tsconfig` path aliases, `exports` maps, nested packages of a monorepo root, C# namespaces and
project references, calls over HTTP between a front end and a back end. Every cross-root edge is marked `crossRoot`.

## Layers

`CodeLayerClassifier` puts a file into a layer from its location only: the root name followed by the path segments.
It is a guess from naming conventions; the API (`layersInferred: true`), the tool text and the UI say so, and each
node carries the rule that matched (`layerRule`). First hit wins:

1. **Tests** — file name `*.test.*`, `*.spec.*`, `*Tests.cs`, `*Test.cs`, `test_*.py`, `*_test.py`, `*_test.go`,
   `*Test.java`, `*Tests.java`; project `*.Tests`, `*.Test`, `*.UnitTests`, `*.IntegrationTests`, `*.Specs`;
   directory `test`, `tests`, `__tests__`, `spec`, `specs`, `e2e`.
2. **Project (assembly) names**, left to right — `*.Api`, `*.WebApi`, `*.Web`, `*.Host`, `*.Server` → API;
   `*.Application`, `*.UseCases` → Application; `*.Domain` → Domain; `*.Infrastructure`, `*.Persistence`, `*.Data`
   → Infrastructure; `*.Desktop`, `*.UI`, `*.Mobile`, `*.Frontend` → UI.
3. **UI directories anywhere** — `desktop`, `ui`, `frontend`, `front-end`, `web`, `webapp`, `client`, `mobile`,
   `mobil`, `src/features`, `components`, `pages`, `views`, `screens`, `widgets`, `layouts`, `hooks` → UI
   (so `desktop/src/services/x.ts` is UI).
4. **Other directories, deepest first** — `api`, `apis`, `controllers`, `controller`, `routes`, `routers`,
   `endpoints`, `handlers` → API; `application`, `services`, `service`, `usecases`, `use-cases`, `use_cases` →
   Application; `domain`, `models`, `model`, `entities`, `entity` → Domain; `infrastructure`, `infra`,
   `persistence`, `repositories`, `repository`, `clients`, `data`, `db`, `database`, `migrations` → Infrastructure.
   The root name is the shallowest segment, so it decides only when nothing inside the root does.
5. Otherwise **Other**.

Directory and project patterns ignore case; file-name patterns do not. The rule table is data
(`CodeLayerClassifier.DefaultRules`); another list can be passed to the constructor.

Display order: UI, API, Application, Domain, Infrastructure, Tests, Other.

## Agent tool `code_graph`

Read-only, same permission as the other `code_*` tools (`SearchCode`). Arguments: `query` (required), `depth`,
`max_nodes`, `direction`. The model reads a layer-by-layer text inside a `<code_graph>` data block (names from
project files are reduced to one line, capped, and cannot open or close the block). The same graph is attached to
the tool call as `displayJson` for the chat card; it is stored with the message and never sent to the model.

## Desktop: the "Kod Grafiği" view and the chat card

Code lives in `desktop/src/features/codeGraph/`. No graph library is used: `layout.ts` is a small layered layout
(one vertical band per layer in the display order, files stacked top to bottom, at most 14 per column) and the
picture is plain SVG. The view, the drawing and the chat card are separate lazy chunks.

- **View** (`CodeGraphView`): opened from the activity bar, from the "Kod indeksi" strip in the Explorer and from a
  chat card. Search box, depth and direction, the drawing, the list, a legend of the edge kinds and the note that
  layers are inferred. A workspace with several roots is queried as one graph (`workspaceId`), a single folder by
  its path. The view asks for at most 150 files; expanding a node adds its direct neighbours (up to 40).
- **Drawing** (`GraphCanvas`): click or Enter on a file opens it at its line; the `+` control or `E` expands its
  neighbours; drag or the arrow keys pan; the wheel, `+`, `-` and the buttons zoom; `0` fits. Cross-root edges are
  dashed. Hover or focus highlights a file's own edges.
- **List** (`GraphLayerList`): the same graph as text, one collapsible group per layer, each file a button, with
  "Kullandığı" / "Kullanan" lines. It is the non-visual alternative: nothing is only in the picture.
- **Chat card** (`CodeGraphCard`): shown under an assistant message whose `code_graph` call carries `displayJson`
  (also while the turn is still streaming): layer counts, a small drawing, the list, "Grafik görünümünde aç".
