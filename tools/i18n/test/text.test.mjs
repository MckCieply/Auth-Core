// Tests of text normalisation and the hashes (spec 0019, "Hashes and the lock"; Review Focus 1).
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { BOM, normalise, sha256, gitBlob, readText, writeText } from '../lib/text.mjs';
import { KIT, makeProject, removeProject } from './helpers.mjs';

test('hashes: CRLF, CR and a byte-order mark give the hashes of the LF text', () => {
  const lf = 'Production use.\nSecurity fixes.\n';
  for (const variant of ['Production use.\r\nSecurity fixes.\r\n', 'Production use.\rSecurity fixes.\r', BOM + 'Production use.\r\nSecurity fixes.\n']) {
    assert.equal(normalise(variant), lf);
    assert.equal(sha256(variant), sha256(lf));
    assert.equal(gitBlob(variant), gitBlob(lf));
  }
  // only a leading byte-order mark is dropped
  assert.equal(normalise('a' + BOM + 'b'), 'a' + BOM + 'b');
  assert.equal(BOM.codePointAt(0), 0xfeff);
});

test('hashes: known vectors of sha256 and the git blob', () => {
  assert.equal(sha256('hello\n'), '5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03');
  assert.equal(gitBlob('hello\n'), 'ce013625030ba8dba906f756967f9e9ca394464a');
  assert.equal(sha256(''), 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855');
  assert.equal(gitBlob(''), 'e69de29bb2d1d6434b8b29ae775ad8c2e48c5391');
  assert.equal(gitBlob('hello\r\n'), 'ce013625030ba8dba906f756967f9e9ca394464a');
});

test('hashes: the blob equals git hash-object of a CRLF and an LF working file', () => {
  const root = makeProject({
    'crlf.md': '- Użycie produkcyjne.\r\n- Poprawki bezpieczeństwa.\r\n',
    'lf.md': '- Użycie produkcyjne.\n- Poprawki bezpieczeństwa.\n',
  });
  try {
    const blobs = [];
    for (const name of ['crlf.md', 'lf.md']) {
      // core.autocrlf=true is how this machine commits: git stores the LF text of a CRLF working file
      const git = execFileSync('git', ['-c', 'core.autocrlf=true', 'hash-object', name], { cwd: root, encoding: 'utf8' }).trim();
      assert.equal(gitBlob(readFileSync(join(root, name), 'utf8')), git, name);
      blobs.push(git);
    }
    assert.equal(blobs[0], blobs[1]);
  } finally {
    removeProject(root);
  }
});

test('hashes: the blob of a kit file equals git hash-object in this checkout', () => {
  const file = join(KIT, 'LICENSE');
  // safe.directory=*: the Linux test container mounts this checkout, owned by another user, and git refuses it otherwise.
  // core.autocrlf=true: the Windows checkout holds CRLF; git hashes the LF text it commits.
  const git = execFileSync('git', ['-c', 'safe.directory=*', '-c', 'core.autocrlf=true', 'hash-object', file], {
    cwd: KIT,
    encoding: 'utf8',
  }).trim();
  assert.equal(gitBlob(readFileSync(file, 'utf8')), git);
});

test('writeText: creates folders and writes LF without a byte-order mark', () => {
  const root = makeProject({});
  try {
    const file = join(root, 'a', 'b', 'c.md');
    writeText(file, BOM + 'one\r\ntwo\r\n');
    assert.equal(readFileSync(file, 'utf8'), 'one\ntwo\n');
    assert.equal(readText(file), 'one\ntwo\n');
  } finally {
    removeProject(root);
  }
});
