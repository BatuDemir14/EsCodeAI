import { describe, expect, it } from 'vitest';
import { makeTool } from '../../test/factories';
import { describeToolLive } from './toolDescriptions';

describe('web tool labels in the work trace', () => {
  it('shows the search query and, once finished, the result count', () => {
    const running = makeTool({ toolName: 'web_search', argumentsJson: '{"query":"vite 7 config"}', durationMs: 0 });
    const done = makeTool({
      toolName: 'web_search',
      argumentsJson: '{"query":"vite 7 config"}',
      displayJson: '{"kind":"web_search","query":"vite 7 config","resultCount":6}'
    });

    expect(describeToolLive(running)).toEqual({ verb: "Web'de aranıyor", target: '"vite 7 config"' });
    expect(describeToolLive(done)).toEqual({ verb: "Web'de aranıyor", target: '"vite 7 config" · 6 sonuç' });
  });

  it('shows the URL of a page fetch and tolerates malformed arguments', () => {
    expect(
      describeToolLive(makeTool({ toolName: 'web_fetch', argumentsJson: '{"url":"https://vitejs.dev/guide"}' }))
    ).toEqual({
      verb: 'Web sayfası okunuyor',
      target: 'https://vitejs.dev/guide'
    });
    expect(describeToolLive(makeTool({ toolName: 'web_search', argumentsJson: '{oops', displayJson: 'nope' }))).toEqual(
      {
        verb: "Web'de aranıyor",
        target: 'sorgu'
      }
    );
  });
});
