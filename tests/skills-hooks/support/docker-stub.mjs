// Stands in for docker in the manifest check's tests (AUTH_CORE_DOCKER = ["<node>", "<this file>"]). It appends its arguments to
// the file DOCKER_STUB_LOG names, then answers as DOCKER_STUB says: {"exit":1,"stdout":"","stderr":"invalid: ...","hang":false}.
// "docker rm -f <name>" always answers 0 at once, so a hanging run can be cleaned up.
import { appendFileSync } from 'node:fs';

const args = process.argv.slice(2);
if (process.env.DOCKER_STUB_LOG) appendFileSync(process.env.DOCKER_STUB_LOG, JSON.stringify(args) + '\n');
if (args[0] === 'rm') process.exit(0);
const answer = JSON.parse(process.env.DOCKER_STUB || '{"exit":0,"stdout":"valid"}');
if (answer.hang) {
  setInterval(() => {}, 1000);
} else {
  process.stdout.write(answer.stdout ?? '');
  process.stderr.write(answer.stderr ?? '');
  process.exitCode = answer.exit ?? 0;
}
