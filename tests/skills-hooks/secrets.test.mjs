// The detectors of secrets.mjs without a process: every detector, the files of settings, the placeholder and clear-reference
// rules, the shape rule, test files, comment lines, and linear time over 10 MiB.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readFileSync } from 'node:fs';
import { DETECTORS, findSecrets, isPlaceholder, isClearReference, hasSecretShape, isSettingsFile, isTestFile } from '../../skills/auth-core-setup/scripts/hooks/secrets.mjs';
import { REPO, secretShaped } from './support/testkit.mjs';

const detectors = (text, path) => findSecrets(text, path).map((f) => f.detector);

test('the eight detectors, in order', () => {
  assert.deepEqual(DETECTORS, ['private key', 'Auth-Core API key', 'Google client secret', 'Microsoft client secret',
    'GitHub client secret', 'password in a connection string', 'password in a URL', 'assigned secret']);
});

test('each detector finds its value in an ordinary file', () => {
  assert.deepEqual(detectors(`key = "${secretShaped('privateKeyHeader')}"\n`, 'app/keys.py'), ['private key']);
  assert.deepEqual(detectors(`token = ${secretShaped('apiKey')}\n`, 'app/main.py'), ['Auth-Core API key']);
  assert.deepEqual(detectors(`id: ${secretShaped('google')}\n`, 'notes.md'), ['Google client secret']);
  assert.deepEqual(detectors(`x ${secretShaped('microsoft')} y\n`, 'notes.md'), ['Microsoft client secret']);
  assert.deepEqual(detectors(`AUTH_GITHUB_CLIENT_SECRET=${secretShaped('github40')}\n`, 'notes.md'), ['GitHub client secret']);
  assert.deepEqual(detectors(`cs = "Host=db;Password=${secretShaped('password')};Database=app"\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`url = postgres://app:${secretShaped('password')}@db:5432/app\n`, 'app/db.py'), ['password in a URL']);
  assert.deepEqual(detectors(`AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, 'settings.ini'), ['assigned secret']);
});

test('the private key header is found inside a one-line JSON value with escaped newlines', () => {
  const json = JSON.stringify({ key: `${secretShaped('privateKeyHeader')}\nMIIB\n-----END RSA PRIVATE KEY-----\n` });
  assert.deepEqual(detectors(json + '\n', 'config/key.json'), ['private key']);
});

test('an API key of one repeated character is a placeholder; a key inside a longer word is not a key', () => {
  assert.deepEqual(detectors(`k=${secretShaped('apiKeyRepeated')}\n`, 'app/main.py'), []);
  assert.deepEqual(detectors(`k=x${secretShaped('apiKey')}\n`, 'app/main.py'), []);
  assert.deepEqual(detectors(`k=${secretShaped('apiKey')}9\n`, 'app/main.py'), []);
});

test('the first five detectors apply to test files; the last three do not', () => {
  assert.deepEqual(detectors(`k = "${secretShaped('apiKey')}"\n`, 'tests/test_keys.py'), ['Auth-Core API key']);
  assert.deepEqual(detectors(`password = "${secretShaped('password')}"\n`, 'tests/test_login.py'), []);
  assert.deepEqual(detectors(`u = "postgres://a:${secretShaped('password')}@db/x"\n`, 'src/e2e/run.ts'), []);
  assert.deepEqual(detectors(`password = "${secretShaped('password')}"\n`, 'src/login.spec.ts'), []);
});

test('a test file is recognised by the path relative to the project root', () => {
  for (const path of ['tests/a.py', 'src/__tests__/a.ts', 'e2e/a.ts', 'spec/a.rb', 'fixtures/a.json', 'a.spec.ts', 'a.test.mjs', 'test_a.py', 'a_test.py', 'conftest.py', 'src/test/a.py']) {
    assert.equal(isTestFile(path), true, path);
  }
  for (const path of ['src/a.py', 'testing/a.py', 'latest/a.py', 'contest.py', 'attest.py']) assert.equal(isTestFile(path), false, path);
});

test('files of settings', () => {
  for (const path of ['.env', '.ENV', 'prod.env', '.env.local', '.env-local', '.env_prod', '.envrc', 'config/.env.prod.example', 'auth-core.env.example', 'auth-core.local.env.example', 'compose.yml', 'a.yaml', 'a.ini', 'a.cfg', 'a.conf', 'a.properties', 'pyproject.toml', 'run.sh', 'run.bash', 'run.ps1', 'Makefile']) {
    assert.equal(isSettingsFile(path), true, path);
  }
  for (const path of ['main.py', 'environment.ts', 'envoy.json', 'README.md', '.envoy.json', 'my.envrc.md']) assert.equal(isSettingsFile(path), false, path);
});

test('in a file of settings an unquoted value is refused unless it is a placeholder or a clear reference', () => {
  const value = secretShaped('password');
  for (const line of [`A_PASSWORD=${value}`, `export A_PASSWORD=${value}`, `$env:A_PASSWORD = ${value}`, `A_PASSWORD := ${value}`, `A_PASSWORD ?= ${value}`, `a_password: ${value}`, `A_PASSWORD=${value} # note`]) {
    assert.deepEqual(detectors(line + '\n', 'run.sh'), ['assigned secret'], line);
  }
  for (const line of ['A_PASSWORD=', 'A_PASSWORD=change-me', 'A_PASSWORD=${A_PASSWORD}', 'A_PASSWORD=$A_PASSWORD', 'A_PASSWORD=$(cat pw)', 'A_PASSWORD=%A_PASSWORD%', 'A_PASSWORD={{ password }}', 'A_PASSWORD=<your password>', 'A_PASSWORD=xxxxxxxxxx', 'A_PASSWORD=********', 'A_PASSWORD=your-password-here', 'A_PASSWORD=dev-password-1', 'A_PASSWORD=short', 'A_PASSWORD=see the vault', 'A_PASSWORD=example-k3Jd9sQwZ', 'AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES=2027-03-01']) {
    assert.deepEqual(detectors(line + '\n', '.env.example'), [], line);
  }
});

test('a value that only contains a placeholder word is refused', () => {
  assert.deepEqual(detectors('A_PASSWORD=passwordK9x2Lq\n', '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors('A_PASSWORD=Sample7Zt9q2\n', 'settings.ini'), ['assigned secret']);
});

test('a secret-shaped verifier secret is refused in .env.example', () => {
  assert.deepEqual(detectors(`AUTH_API_KEYS_VERIFIER_SECRET=${secretShaped('base64x48')}\n`, '.env.example'), ['assigned secret']);
});

test('quoted values in a file of settings are read like unquoted ones', () => {
  const hex = secretShaped('hex64');
  assert.deepEqual(detectors(`POSTGRES_PASSWORD="${hex}"\n`, '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors(`    POSTGRES_PASSWORD: "${hex}"\n`, 'compose.yml'), ['assigned secret']);
  assert.deepEqual(detectors("password: 'correct horse battery staple'\n", 'config.yaml'), ['assigned secret']);
  assert.deepEqual(detectors("password: 'correct horse battery staple'\n", '.env'), ['assigned secret']);
  assert.deepEqual(detectors("password: 'see the vault'\n", 'config.yaml'), []);
  assert.deepEqual(detectors("db_password = '${DB_PASSWORD}'\n", 'app.toml'), []);
});

test('in other files a quoted value counts only with the shape of a secret', () => {
  assert.deepEqual(detectors(`DB_PASSWORD = "${secretShaped('hex64')}"\n`, 'app/settings.py'), ['assigned secret']);
  for (let i = 0; i < 20; i += 1) {
    for (const value of [secretShaped('hex64'), secretShaped('base64x48'), '/' + secretShaped('base64x48')]) {
      assert.deepEqual(detectors(`API_SECRET = "${value}"\n`, 'app/settings.py'), ['assigned secret'], value);
    }
  }
  assert.deepEqual(detectors('password = "./config/app.yaml"\n', 'app/settings.py'), []);
  assert.deepEqual(detectors('password_file = "/var/lib/app"\n', 'app/settings.py'), []);
  assert.deepEqual(detectors('secret_url = "https://vault.example.invalid/app"\n', 'app/settings.py'), []);
  assert.deepEqual(detectors('password = "hunter22"\n', 'app/settings.py'), []);
  assert.deepEqual(detectors('password = "correct horse battery staple"\n', 'app/settings.py'), []);
  assert.deepEqual(detectors(`password = "${secretShaped('password')}"\n`, 'app/settings.py'), ['assigned secret']);
  assert.deepEqual(detectors(`password = ${secretShaped('password')}\n`, 'app/settings.py'), []);
});

test('the texts of the Angular sample, a permission and an ISO date pass, with LF and with CR LF', () => {
  const texts = readFileSync(join(REPO, 'samples', 'notes-web', 'src', 'app', 'texts.ts'), 'utf8');
  assert.deepEqual(findSecrets(texts, 'src/app/texts.ts'), []);
  assert.deepEqual(findSecrets(texts.replace(/\r?\n/g, '\r\n'), 'src/app/texts.ts'), []);
  assert.deepEqual(detectors('permissions: [secrets:reset_all, secrets:read]\r\n', 'auth.yaml'), []);
  assert.deepEqual(detectors('AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES=2027-03-01\r\n', '.env.example'), []);
});

test('a connection string, and code that passes a password by name (M14)', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`cs = "Host=db;Password=${value}"\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`cs = "Pwd=${value}; Host=db"\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors('conn = connect(password=settings.db_password)\n', 'app/db.py'), []);
  assert.deepEqual(detectors('cs = "Host=db;Password=${DB_PASSWORD}"\n', 'app/db.py'), []);
});

test('a URL password may hold a slash; a port before a path is not a password (P1-8)', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`url = postgres://app:${value}/Xy9@db:5432/app\n`, 'app/db.py'), ['password in a URL']);
  assert.deepEqual(detectors(`see https://example.com:8443/users/@alice and https://example.com/a/b@c\n`, 'notes.md'), []);
  assert.deepEqual(detectors('url = postgres://app:${DB_PASSWORD}@db/app\n', 'app/db.py'), []);
});

test('a libpq DSN and a lone quoted Password= are caught when the value has the shape of a secret (M14 as amended)', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`dsn = "host=db password=${value} dbname=app"\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`DSN = 'host=db user=app pwd=${value}'\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`cs = "Password=${value}"\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`password=${value}\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors('dsn = "host=db password=hunter22 dbname=app"\n', 'app/db.py'), []);
  assert.deepEqual(detectors('dsn = "host=db password=${DB_PASSWORD} dbname=app"\n', 'app/db.py'), []);
  assert.deepEqual(detectors('conn = connect(host=db, password=settings.db_password)\n', 'app/db.py'), []);
  assert.deepEqual(detectors(`conn = connect(password=${value})\n`, 'app/db.py'), []);
});

test('a GitHub secret needs both words in the name and exactly 40 hex digits', () => {
  const hex = secretShaped('github40');
  assert.deepEqual(detectors(`github_client_secret: "${hex}"\n`, 'app/config.ts'), ['GitHub client secret']);
  assert.deepEqual(detectors(`Fixed in commit ${hex} of the github repository.\n`, 'NOTES.md'), []);
  assert.deepEqual(detectors(`GITHUB_SECRET=${hex}0\n`, 'notes.md'), []);
});

test('comment lines: prose passes, a commented-out single token is caught', () => {
  assert.deepEqual(detectors('# secret: set it in .env (git-ignored), never in this file\n', 'compose.yml'), []);
  assert.deepEqual(detectors(`# AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors(`; AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, 'app.ini'), ['assigned secret']);
  assert.deepEqual(detectors(`## AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors(`#AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors(`  ##  AUTH_SMTP_PASSWORD=${secretShaped('password')}\n`, '.env.example'), ['assigned secret']);
});

test('a Dockerfile ENV line is a line of settings', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`ENV APP_PASSWORD=${value}\n`, 'Dockerfile'), ['assigned secret']);
  assert.deepEqual(detectors(`ENV APP_PASSWORD ${value}\n`, 'Dockerfile'), ['assigned secret']);
  assert.deepEqual(detectors(`RUN echo APP_PASSWORD=${value}\n`, 'Dockerfile'), []);
});

test('one finding per line and detector, with the line number and the name, never the value', () => {
  const value = secretShaped('password');
  const findings = findSecrets(`a=1\nA_PASSWORD=${value}\nB_PASSWORD=${value}\n`, '.env.example');
  assert.deepEqual(findings, [{ line: 2, detector: 'assigned secret', name: 'A_PASSWORD' }, { line: 3, detector: 'assigned secret', name: 'B_PASSWORD' }]);
  assert.ok(!JSON.stringify(findings).includes(value));
});

test('placeholder, clear reference and shape rules on their own', () => {
  assert.equal(isPlaceholder('change-me'), true);
  assert.equal(isPlaceholder('CHANGE_ME_123'), true);
  assert.equal(isPlaceholder('replace.me 2'), true);
  assert.equal(isPlaceholder('passwordK9x2Lq'), false);
  assert.equal(isClearReference('see the vault'), true);
  assert.equal(isClearReference('read from the env var'), true);
  assert.equal(isClearReference('correct horse battery staple'), false);
  assert.equal(hasSecretShape('a'.repeat(32)), true);
  assert.equal(hasSecretShape('Password'), false);
  assert.equal(hasSecretShape('C:/data/app.db'), false);
});

test('NUL bytes are removed before the scan', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`A_PASS${String.fromCharCode(0)}WORD=${value}\n`, '.env.example'), ['assigned secret']);
});

test('10 MiB in each hostile shape is scanned in under 2.5 seconds', () => {
  const mib = 1024 * 1024;
  const shapes = [
    'a'.repeat(10 * mib),
    ('b'.repeat(1023) + '\n').repeat(10 * 1024),
    'password=' + 'c'.repeat(10 * mib),
    '='.repeat(5 * mib) + ' '.repeat(5 * mib),
    '://'.repeat(3 * mib),
    '<${{%'.repeat(2 * mib),
    'x_password: "' + 'd'.repeat(10 * mib),
    '\n'.repeat(10 * mib),
    '\r\n'.repeat(5 * mib),
  ];
  for (const text of shapes) {
    const started = Date.now();
    findSecrets(text, '.env');
    const ms = Date.now() - started;
    assert.ok(ms < 2500, `took ${ms} ms`);
  }
});
