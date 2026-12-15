import React from 'react';
import { CircleX, Info, Lightbulb, Play, TriangleAlert } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import type { WorkspaceRoot } from '../../../types/api';
import type { DiagnosticSeverity, FileDiagnostic, LanguageServerStatus } from '../../../types/diagnostics';
import { useEditorStore } from '../../editor/store';
import { addressOf, isMultiRoot, tryLocate } from '../../explorer/roots';
import { useWorkspaceRoots } from '../../explorer/store';
import { countDiagnostics, filesOfRoot } from '../model';
import { useDiagnosticsStore } from '../store';
import { canStartServer, serverStateText, SEVERITY_LABEL } from '../statusText';

const SeverityIcon: React.FC<{ severity: DiagnosticSeverity }> = ({ severity }) => {
  switch (severity) {
    case 'error':
      return <CircleX size={12} color="var(--danger)" aria-hidden />;
    case 'warning':
      return <TriangleAlert size={12} color="var(--warning)" aria-hidden />;
    case 'hint':
      return <Lightbulb size={12} color="var(--text-muted)" aria-hidden />;
    default:
      return <Info size={12} color="var(--accent)" aria-hidden />;
  }
};

/** Open files of a root, as root-relative paths (re-synced after a server is started). */
function openRelsOf(roots: readonly WorkspaceRoot[], root: WorkspaceRoot): string[] {
  return useEditorStore
    .getState()
    .openFiles.map((f) => tryLocate(roots, f.relativePath))
    .filter((loc) => loc !== null && loc.root.path === root.path && loc.rel !== '')
    .map((loc) => loc!.rel);
}

const ServerStatusLine: React.FC<{ root: WorkspaceRoot; roots: readonly WorkspaceRoot[]; s: LanguageServerStatus }> = ({
  root,
  roots,
  s
}) => (
  <div className="problems-server" data-state={s.state}>
    <span>
      <strong>{s.displayName}</strong>: {serverStateText(s.state)}
    </span>
    {s.state === 'not_installed' && s.installHint && <code className="problems-hint">{s.installHint}</code>}
    {s.message && s.state !== 'running' && <span className="problems-server-message">{s.message}</span>}
    {canStartServer(s) && (
      <button
        className="btn"
        style={{ padding: '1px 8px', fontSize: 11 }}
        title={s.command ? `Çalıştırılacak komut: ${s.command}` : undefined}
        aria-label={`${s.displayName} dil sunucusunu başlat`}
        onClick={() => void useDiagnosticsStore.getState().startServer(root.path, s.language, openRelsOf(roots, root))}
      >
        <Play size={10} style={{ marginRight: 4, verticalAlign: 'middle' }} />
        Başlat
      </button>
    )}
  </div>
);

const ProblemRow: React.FC<{ d: FileDiagnostic; address: string }> = ({ d, address }) => {
  const origin = [d.source, d.code].filter(Boolean).join(' ');
  return (
    <div
      className="problems-row"
      title={`${address}:${d.line}:${d.column}`}
      {...pressable(() => void useEditorStore.getState().openFile(address, d.line))}
    >
      <SeverityIcon severity={d.severity} />
      <span className="visually-hidden">{SEVERITY_LABEL[d.severity] ?? d.severity}: </span>
      <span className="problems-message">{d.message}</span>
      {origin && <span className="problems-origin">{origin}</span>}
      <span className="problems-position">
        [{d.line}:{d.column}]
      </span>
    </div>
  );
};

const RootProblems: React.FC<{ root: WorkspaceRoot; roots: readonly WorkspaceRoot[] }> = ({ root, roots }) => {
  const rootFiles = useDiagnosticsStore((s) => s.files[root.path]);
  const servers = useDiagnosticsStore((s) => s.servers[root.path]);
  const files = filesOfRoot(rootFiles);
  const multi = isMultiRoot(roots);
  if (files.length === 0 && !servers?.length) return null;
  const problemCount = files.reduce((n, f) => n + f.diagnostics.length, 0);

  return (
    <section className="problems-root" aria-label={multi ? `Sorunlar: ${root.name}` : 'Sorunlar'}>
      {multi && (
        <div className="group-heading">
          {root.name} <span className="group-heading-count">({problemCount})</span>
        </div>
      )}
      {servers?.map((s) => (
        <ServerStatusLine key={s.language} root={root} roots={roots} s={s} />
      ))}
      {files.map(({ rel, diagnostics }) => {
        const address = addressOf(roots, root, rel);
        const c = countDiagnostics(diagnostics);
        return (
          <div key={rel} className="problems-file" aria-label={`${rel}: ${c.errors} hata, ${c.warnings} uyarı`}>
            <div className="problems-file-name">
              <span>{rel}</span>
              <span className="group-heading-count">({diagnostics.length})</span>
            </div>
            {diagnostics.map((d, i) => (
              <ProblemRow key={`${d.line}:${d.column}:${i}`} d={d} address={address} />
            ))}
          </div>
        );
      })}
    </section>
  );
};

/** Bottom-dock list of language-server problems: per root, per file; a row opens the file at its line. */
export const ProblemsPanel: React.FC = () => {
  const roots = useWorkspaceRoots();
  const files = useDiagnosticsStore((s) => s.files);

  return (
    <div className="problems-panel">
      {roots.map((root) => (
        <RootProblems key={root.path} root={root} roots={roots} />
      ))}
      {!roots.some((r) => filesOfRoot(files[r.path]).length > 0) && (
        <div className="problems-empty">Sorun bulunamadı.</div>
      )}
    </div>
  );
};
