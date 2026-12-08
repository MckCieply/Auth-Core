// The support module of the fixture tests: the placeholders are filled literally, and the local-data patterns see each form (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { LOCAL_DATA, fill } from './support/fixtures.mjs';

const BACKSLASH = String.fromCharCode(92);

test('fill puts the text in literally: the replacement patterns of String.replace mean nothing', () => {
  const text = "a$&b$'c$`d$$e";
  assert.equal(fill('x __TEXT__ y __NEW__', '/r', 'forward', text), `x ${text} y ${text}`);
  assert.deepEqual(fill({ a: ['__TEXT__'] }, '/r', 'forward', '$&'), { a: ['$&'] });
});

test('fill writes the project folder in the form asked for', () => {
  const root = `C:${BACKSLASH}p${BACKSLASH}q`;
  assert.equal(fill('/__PROJECT__/a/b.txt', root, 'forward', ''), 'C:/p/q/a/b.txt');
  assert.equal(fill('/__PROJECT__', root, 'forward', ''), 'C:/p/q');
});

test('every local-data pattern matches its own example and none matches the placeholders', () => {
  const examples = {
    'a drive-letter path': `C:${BACKSLASH}Users${BACKSLASH}x`,
    'a URL-encoded drive-letter path': 'C%3A%5CUsers',
    '/Users/': '/users/x',
    '/home/': '/home/x',
    AppData: 'appdata',
    '/tmp/': '/tmp/x',
    'an 8.3 short name': 'JDOE~1',
    'an @ address': 'a@b.example',
    'a UUID': '123e4567-e89b-12d3-a456-426614174000',
    'an ISO time': '2026-12-07T10:11:12Z',
  };
  assert.deepEqual(LOCAL_DATA.map(([what]) => what).sort(), Object.keys(examples).sort());
  for (const [what, pattern] of LOCAL_DATA) assert.ok(pattern.test(examples[what]), what);
  const placeholders = '/__PROJECT__/a /__HOME__/b /__TRANSCRIPT__ __ID__ __TIME__ __USER__ __EMAIL__ __TEXT__ __NEW__';
  for (const [what, pattern] of LOCAL_DATA) assert.ok(!pattern.test(placeholders), `${what} matches a placeholder`);
});
