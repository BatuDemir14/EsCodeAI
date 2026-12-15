import React from 'react';
import { Plus } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import type { McpTransport } from '../../../types/mcp';
import { useMcpStore } from '../store';
import { parsePairs, splitArgs } from '../statusText';

/** Adds a user-level MCP server. Values typed here are stored encrypted and never shown again. */
export const McpServerForm: React.FC = () => {
  const [name, setName] = useDraftState('mcp.name', '');
  const [transport, setTransport] = useDraftState<McpTransport>('mcp.transport', 'stdio');
  const [command, setCommand] = useDraftState('mcp.command', '');
  const [args, setArgs] = useDraftState('mcp.args', '');
  const [env, setEnv] = useDraftState('mcp.env', '');
  const [url, setUrl] = useDraftState('mcp.url', '');
  const [headers, setHeaders] = useDraftState('mcp.headers', '');

  const submit = async () => {
    if (!name.trim()) return;
    const ok = await useMcpStore.getState().save({
      name: name.trim(),
      transport,
      command: command.trim(),
      args: splitArgs(args),
      env: parsePairs(env),
      url: url.trim(),
      headers: parsePairs(headers, ':'),
      isEnabled: true
    });
    if (ok) {
      setName('');
      setCommand('');
      setArgs('');
      setEnv('');
      setUrl('');
      setHeaders('');
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 6 }}>
      <div style={{ display: 'flex', gap: 4 }}>
        <input
          className="input-field"
          placeholder="Sunucu adı (ör. github)"
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
        <select
          className="input-field"
          style={{ width: 90 }}
          aria-label="Taşıma"
          value={transport}
          onChange={(e) => setTransport(e.target.value as McpTransport)}
        >
          <option value="stdio">stdio</option>
          <option value="http">http</option>
        </select>
      </div>
      {transport === 'stdio' ? (
        <>
          <input
            className="input-field"
            placeholder="Komut (kabuk olmadan çalışır, ör. npx)"
            value={command}
            onChange={(e) => setCommand(e.target.value)}
          />
          <input
            className="input-field"
            placeholder="Argümanlar (ör. -y @modelcontextprotocol/server-everything)"
            value={args}
            onChange={(e) => setArgs(e.target.value)}
          />
          <textarea
            className="input-field"
            rows={2}
            placeholder={'Ortam değişkenleri, satır başına AD=değer (şifreli saklanır)'}
            value={env}
            onChange={(e) => setEnv(e.target.value)}
          />
        </>
      ) : (
        <>
          <input
            className="input-field"
            placeholder="https://sunucu.example/mcp"
            value={url}
            onChange={(e) => setUrl(e.target.value)}
          />
          <textarea
            className="input-field"
            rows={2}
            placeholder={'Başlıklar, satır başına Ad: değer (şifreli saklanır)'}
            value={headers}
            onChange={(e) => setHeaders(e.target.value)}
          />
        </>
      )}
      <button className="btn" onClick={submit}>
        <Plus size={12} /> MCP Sunucusu Ekle
      </button>
    </div>
  );
};
