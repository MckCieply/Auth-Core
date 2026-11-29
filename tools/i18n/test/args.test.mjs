// Tests of the command line: the argument parser and the exit codes (spec 0019, "Commands"; the plan's CLI interface).
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { parseArgs, UsageError } from '../lib/args.mjs';
import { CAUSES } from '../lib/status.mjs';
import { smallProject, removeProject, runCli, lines } from './helpers.mjs';

test('args: --config before or after the command, usage errors', () => {
  assert.deepEqual(parseArgs(['--config', 'i18n/config.json', 'check', '--locale', 'pl']),
    { command: 'check', config: 'i18n/config.json', positionals: [], flags: {}, values: { locale: 'pl' } });
  assert.deepEqual(parseArgs(['check', '--no-lock', '--json', '--config', 'i18n/config.json']),
    { command: 'check', config: 'i18n/config.json', positionals: [], flags: { 'no-lock': true, json: true }, values: {} });
  assert.deepEqual(parseArgs(['lock', '--all', '--all', '--by', 'human', '--reviewed', 'owner', '--prune', '--config', 'c.json']),
    { command: 'lock', config: 'c.json', positionals: ['--all', '--all'], flags: { prune: true }, values: { by: 'human', reviewed: 'owner' } });
  assert.deepEqual(parseArgs(['confirm', 'pages:a.md', '--reason', 'a typo', '--locales', 'pl,de', '--date', '2026-12-04', '--config', 'c.json']),
    { command: 'confirm', config: 'c.json', positionals: ['pages:a.md'], flags: {}, values: { reason: 'a typo', locales: 'pl,de', date: '2026-12-04' } });
  assert.deepEqual(parseArgs(['context', 'copy:/headline', 'pl', '--config', 'c.json']),
    { command: 'context', config: 'c.json', positionals: ['copy:/headline', 'pl'], flags: {}, values: {} });
  const cases = [
    [[], 'no command'],
    [['--config'], '--config needs a path'],
    [['status'], '--config is required'],
    [['translate', '--config', 'c.json'], 'unknown command translate'],
    [['status', '--unit', 'x', '--config', 'c.json'], 'unknown option --unit for status'],
    [['check', '--unit', '--config', 'c.json'], '--unit needs a value'],
    [['context', 'pages:a.md', '--config', 'c.json'], 'context takes 2 positional arguments, got 1'],
    [['confirm', 'pages:a.md', '--config', 'c.json'], 'confirm needs --reason'],
    [['lock', '--all', '--all', '--by', 'robot', '--config', 'c.json'], '--by must be machine or human'],
    [['lock', '--all', '--all', '--reviewed', 'nobody', '--config', 'c.json'], '--reviewed must be agent, owner, human or none'],
    [['lock', '--all', '--all', '--date', '2026-13-01', '--config', 'c.json'], '--date must be YYYY-MM-DD'],
    [['confirm', 'pages:a.md', '--reason', 'x', '--date', '2026-12-1', '--config', 'c.json'], '--date must be YYYY-MM-DD'],
  ];
  for (const [argv, message] of cases) {
    assert.throws(() => parseArgs(argv), (error) => error instanceof UsageError && error.message === message, argv.join(' '));
  }
});

test('cli: exit 0 on ok, 1 on an error, 2 on a usage error', () => {
  const root = smallProject();
  const config = join(root, 'i18n', 'config.json');
  try {
    assert.deepEqual(runCli(['--config', config, 'check', '--no-lock']), { code: 0, out: lines('i18n check: ok'), err: '' });
    assert.deepEqual(runCli(['check', '--config', config]), {
      code: 1,
      out: lines('i18n check: 2 problems', `  pages:price.md [pl, xx]: ${CAUSES.unlocked}`, `  copy:/fitButton [pl, xx]: ${CAUSES.unlocked}`),
      err: '',
    });
    const json = runCli(['check', '--json', '--config', config]);
    assert.equal(json.code, 1);
    assert.deepEqual(JSON.parse(json.out), [
      { level: 'error', unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
      { level: 'error', unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
    ]);
    assert.equal(runCli(['status', '--config', config]).code, 0);
    assert.deepEqual(runCli(['check', '--unit', 'pages:nope.md', '--config', config]),
      { code: 1, out: lines('i18n check: no unit pages:nope.md'), err: '' });
    const usage = runCli(['check', '--unit']);
    assert.equal(usage.code, 2);
    assert.equal(usage.out, '');
    assert.ok(usage.err.startsWith('i18n: --config is required\nusage: node tools/i18n/cli.mjs <command> --config <path> [options]\n'));
    const missing = join(root, 'nope.json');
    assert.deepEqual(runCli(['status', '--config', missing]),
      { code: 2, out: '', err: lines(`i18n: ${missing}: cannot read the config (ENOENT)`) });
  } finally {
    removeProject(root);
  }
});
