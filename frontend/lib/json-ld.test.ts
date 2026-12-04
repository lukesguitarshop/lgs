import { describe, expect, it } from 'vitest';
import { jsonLdHtml } from './json-ld';

describe('jsonLdHtml', () => {
  it('never emits a raw "<", so a script tag cannot be closed from inside the data', () => {
    const html = jsonLdHtml({ name: '</script><script>alert(1)</script>' });
    expect(html).not.toContain('<');
    expect(html).toContain(String.fromCharCode(92) + 'u003c/script>');
  });

  it('still parses back to the original data', () => {
    const data = { name: 'A < B', nested: ['<p>x</p>'] };
    expect(JSON.parse(jsonLdHtml(data))).toEqual(data);
  });
});
