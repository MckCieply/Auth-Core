// Text normalisation and the two hashes of spec 0019 ("Hashes and the lock"): a leading BOM is dropped, CRLF and CR become LF;
// sha256 is the hex SHA-256 of the UTF-8 bytes; blob is the git blob id of the same bytes, computed without calling git.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname } from 'node:path';

export const BOM = String.fromCharCode(0xfeff);

export function normalise(text) {
  const withoutBom = text.startsWith(BOM) ? text.slice(1) : text;
  return withoutBom.replace(/\r\n?/g, '\n');
}

export function sha256(text) {
  return createHash('sha256').update(normalise(text), 'utf8').digest('hex');
}

export function gitBlob(text) {
  const bytes = Buffer.from(normalise(text), 'utf8');
  return createHash('sha1').update('blob ' + bytes.length + '\0').update(bytes).digest('hex');
}

export function readText(file) {
  return normalise(readFileSync(file, 'utf8'));
}

export function writeText(file, text) {
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, normalise(text), 'utf8');
}
