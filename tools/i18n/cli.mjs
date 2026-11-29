#!/usr/bin/env node
// The command line of the i18n kit (spec 0019, "Commands"): node tools/i18n/cli.mjs <command> --config <path> [options].
// Exit 0, 1 on an error or a refusal, 2 on a usage error or a config it cannot read (the message goes to stderr).
import { parseArgs, UsageError, USAGE } from './lib/args.mjs';
import { openProject } from './lib/project.mjs';
import { runStatus, runCheckCommand, runLock, runConfirm } from './lib/commands.mjs';
import { runContext } from './lib/context.mjs';
import { runRemember } from './lib/memory.mjs';

const HANDLERS = {
  status: runStatus,
  check: runCheckCommand,
  context: runContext,
  lock: runLock,
  confirm: runConfirm,
  remember: runRemember,
};

try {
  const parsed = parseArgs(process.argv.slice(2));
  const project = openProject(parsed.config);
  const { code, out } = HANDLERS[parsed.command](project, parsed);
  process.stdout.write(out + '\n');
  process.exitCode = code;
} catch (error) {
  process.stderr.write(error instanceof UsageError ? `i18n: ${error.message}\n${USAGE}\n` : `i18n: ${error.message}\n`);
  process.exitCode = 2;
}
