// The arguments of the command line (spec 0019, "Commands"). --config may stand before or after the command; --all is a positional.
export class UsageError extends Error {}

export const USAGE = [
  'usage: node tools/i18n/cli.mjs <command> --config <path> [options]',
  '  status [--json]',
  '  check [--json] [--unit <unit>] [--locale <locale>] [--no-lock]',
  '  context <unit> <locale>',
  '  lock <unit or --all> <locale or --all> [--by machine|human] [--reviewed agent|owner|human|none] [--date YYYY-MM-DD] [--prune]',
  '  confirm <unit> --reason "<text>" [--locales a,b] [--date YYYY-MM-DD]',
  '  remember [--locale <locale>]',
  'an option value cannot start with "--".',
].join('\n');

export const COMMANDS = {
  status: { positionals: 0, flags: ['json'], values: [] },
  check: { positionals: 0, flags: ['json', 'no-lock'], values: ['unit', 'locale'] },
  context: { positionals: 2, flags: [], values: [] },
  lock: { positionals: 2, flags: ['prune'], values: ['by', 'reviewed', 'date'] },
  confirm: { positionals: 1, flags: [], values: ['reason', 'locales', 'date'], required: ['reason'] },
  remember: { positionals: 0, flags: [], values: ['locale'] },
};

const BY = ['machine', 'human'];
const REVIEWED = ['agent', 'owner', 'human', 'none'];

function isDate(text) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(text)) return false;
  const date = new Date(text + 'T00:00:00Z');
  return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === text;
}

export function parseArgs(argv) {
  const rest = [];
  let config = null;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] !== '--config') {
      rest.push(argv[i]);
      continue;
    }
    const value = argv[i + 1];
    if (value === undefined || value === '' || value.startsWith('--')) throw new UsageError('--config needs a path');
    config = value;
    i++;
  }
  if (rest.length === 0) throw new UsageError('no command');
  const [command, ...args] = rest;
  if (!Object.hasOwn(COMMANDS, command)) throw new UsageError(`unknown command ${command}`);
  if (config === null) throw new UsageError('--config is required');
  const spec = COMMANDS[command];
  const positionals = [];
  const flags = {};
  const values = {};
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    if (arg === '--all' || !arg.startsWith('--')) {
      positionals.push(arg);
      continue;
    }
    const name = arg.slice(2);
    if (spec.flags.includes(name)) {
      flags[name] = true;
    } else if (spec.values.includes(name)) {
      const value = args[i + 1];
      if (value === undefined || value.startsWith('--')) throw new UsageError(`--${name} needs a value`);
      values[name] = value;
      i++;
    } else {
      throw new UsageError(`unknown option --${name} for ${command}`);
    }
  }
  if (positionals.length !== spec.positionals) {
    throw new UsageError(`${command} takes ${spec.positionals} positional arguments, got ${positionals.length}`);
  }
  for (const name of spec.required ?? []) if (!(name in values)) throw new UsageError(`${command} needs --${name}`);
  if ('by' in values && !BY.includes(values.by)) throw new UsageError('--by must be machine or human');
  if ('reviewed' in values && !REVIEWED.includes(values.reviewed)) throw new UsageError('--reviewed must be agent, owner, human or none');
  if ('date' in values && !isDate(values.date)) throw new UsageError('--date must be YYYY-MM-DD');
  return { command, config, positionals, flags, values };
}
