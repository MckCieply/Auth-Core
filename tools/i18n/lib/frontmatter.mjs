// Front matter of spec 0019 ("The block reader"): a YAML subset, scalars and one level of nesting, plain or quoted. Anything
// else (lists, block scalars, deeper nesting, tabs) is an error naming its line, never a silent pass.
const KEY = /^([A-Za-z_][\w.-]*):(?:[ ]+(.*))?\s*$/;

function parseValue(raw) {
  const text = raw.trim();
  if (/^[|>][+-]?\d*$/.test(text)) return { error: 'a block scalar (| or >) in the front matter is not supported' };
  if (text.startsWith('"')) {
    let value = '';
    for (let i = 1; i < text.length; i++) {
      const c = text[i];
      if (c === '\\' && (text[i + 1] === '"' || text[i + 1] === '\\')) {
        value += text[i + 1];
        i += 1;
      } else if (c === '"') {
        const rest = text.slice(i + 1).trim();
        return rest === '' || rest.startsWith('#') ? { value } : { error: 'the front matter line cannot be read' };
      } else {
        value += c;
      }
    }
    return { error: 'a double-quoted value is not closed' };
  }
  if (text.startsWith("'")) {
    let value = '';
    for (let i = 1; i < text.length; i++) {
      const c = text[i];
      if (c === "'" && text[i + 1] === "'") {
        value += "'";
        i += 1;
      } else if (c === "'") {
        const rest = text.slice(i + 1).trim();
        return rest === '' || rest.startsWith('#') ? { value } : { error: 'the front matter line cannot be read' };
      } else {
        value += c;
      }
    }
    return { error: 'a single-quoted value is not closed' };
  }
  if (text.startsWith('[') || text.startsWith('{')) return { value: text };
  return { value: text.replace(/\s+#.*$/, '') };
}

export function readFrontMatter(lines) {
  if (lines[0]?.trimEnd() !== '---') return { entries: [], bodyStart: 0, errors: [] };
  const close = lines.findIndex((line, index) => index > 0 && line.trimEnd() === '---');
  if (close === -1) {
    return { entries: [], bodyStart: lines.length, errors: [{ line: 1, message: 'the front matter is not closed' }] };
  }
  const entries = [];
  const errors = [];
  let parent = null;
  const addEntry = (key, raw, line) => {
    const parsed = parseValue(raw);
    if (parsed.error) errors.push({ line, message: parsed.error });
    else entries.push({ key, value: parsed.value, raw, line });
  };
  const closeParent = () => {
    if (parent && parent.children === 0) entries.push({ key: parent.key, value: '', raw: '', line: parent.line });
    parent = null;
  };
  for (let i = 1; i < close; i++) {
    const line = lines[i];
    const number = i + 1;
    if (line.trim() === '' || line.trimStart().startsWith('#')) continue;
    const fail = (message) => errors.push({ line: number, message });
    if (/^ *\t/.test(line)) {
      fail('a tab in the front matter is not supported');
      continue;
    }
    const indent = line.length - line.trimStart().length;
    const body = line.trim();
    if (body === '-' || body.startsWith('- ')) {
      fail('a list in the front matter is not supported');
      continue;
    }
    const match = KEY.exec(body);
    if (!match) {
      fail('the front matter line cannot be read');
      continue;
    }
    const [, key, value] = match;
    const empty = value === undefined || value.trim() === '';
    if (indent === 0) {
      closeParent();
      if (empty) parent = { key, indent: undefined, line: number, children: 0 };
      else addEntry(key, value, number);
      continue;
    }
    if (!parent) {
      fail('an indented front matter line belongs to no key');
      continue;
    }
    if (parent.indent === undefined) parent.indent = indent;
    if (indent !== parent.indent || empty) {
      fail('front matter nested deeper than one level is not supported');
      continue;
    }
    parent.children += 1;
    addEntry(`${parent.key}.${key}`, value, number);
  }
  closeParent();
  return { entries, bodyStart: close + 1, errors };
}
