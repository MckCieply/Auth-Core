// The detectors of secrets.mjs without a process: every detector, the files of settings, the placeholder and clear-reference
// rules, the shape rule, test files, comment lines, and linear time over 10 MiB.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readFileSync } from 'node:fs';
import { DETECTORS, findSecrets, findSecretsInLines, isPlaceholder, isClearReference, hasSecretShape, isSettingsFile, isTestFile } from '../../skills/auth-core-setup/scripts/hooks/secrets.mjs';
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
    '-----BEGIN '.repeat(Math.ceil(10 * mib / 11)),
    ';Pwd='.repeat(2 * mib),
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

test('a reference first on a settings line does not hide a secret later on it (I1)', () => {
  const hex = secretShaped('hex64');
  const value = secretShaped('password');
  assert.deepEqual(detectors(`docker run -e DB_PASSWORD=$DB_PASSWORD -e API_SECRET=${hex}\n`, 'run.sh'), ['assigned secret']);
  assert.deepEqual(detectors('docker run -e DB_PASSWORD=${DB_PASSWORD} -e API_SECRET=' + value + '\n', 'run.sh'), ['assigned secret']);
  assert.deepEqual(detectors(`environment: {A_PASSWORD: change-me, B_SECRET: ${hex}}\n`, 'compose.yml'), ['assigned secret']);
  assert.deepEqual(detectors(`A_PASSWORD=${value} FOO=bar\n`, 'run.sh'), ['assigned secret']);
  assert.deepEqual(detectors('docker run -e DB_PASSWORD=$DB_PASSWORD -e API_SECRET=${API_SECRET}\n', 'run.sh'), []);
});

test('a space and # earlier in a code line does not hide an assignment after it (I2)', () => {
  assert.deepEqual(detectors(`note = "see #1"; API_SECRET = "${secretShaped('hex64')}"\n`, 'app/main.py'), ['assigned secret']);
  assert.deepEqual(detectors(`const a = "x #y", apiKey = "${secretShaped('base64x48')}";\n`, 'app/main.ts'), ['assigned secret']);
  assert.deepEqual(detectors(`A_PASSWORD=short # ${secretShaped('password')}\n`, '.env.example'), []);
  assert.deepEqual(detectors(`A_PASSWORD=short#${secretShaped('password')}\n`, '.env.example'), ['assigned secret']);
});

test('the PGP private key header is a private key (M1)', () => {
  assert.deepEqual(detectors('-----BEGIN ' + 'PGP ' + 'PRIVATE KEY BLOCK-----\n', 'notes.md'), ['private key']);
});

test('digits and separators are a placeholder only up to 10 characters (M2)', () => {
  assert.deepEqual(detectors('A_PASSWORD=1234567890\n', '.env.example'), []);
  assert.deepEqual(detectors('A_PASSWORD=2027-03-01\n', '.env.example'), []);
  assert.deepEqual(detectors('A_PASSWORD=1234567890123456\n', '.env.example'), ['assigned secret']);
  assert.deepEqual(detectors('A_PASSWORD=4821-9930-1175\n', '.env.example'), ['assigned secret']);
});

test('a ";" that only ends the value needs the shape of a secret (M4)', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors('String password=config.value;\n', 'app/Db.java'), []);
  assert.deepEqual(detectors(`x = foo(a,Pwd=${value};\n`, 'app/db.py'), ['password in a connection string']);
  assert.deepEqual(detectors(`dbPassword=${value};x\n`, 'app/db.py'), []);
});

test('an escaped quote does not close a quoted value (M5)', () => {
  assert.deepEqual(detectors(`password: "ab\\"${secretShaped('password')}zz"\n`, 'compose.yml'), ['assigned secret']);
});

test('findSecretsInLines keeps the given numbers and drops CR and NUL (M7)', () => {
  const value = secretShaped('password');
  const entries = [[7, 'A_PASS' + String.fromCharCode(0) + 'WORD=' + value + '\r'], [9, 'B_PASSWORD=change-me\r'], [12, `C_PASSWORD=${value}`]];
  assert.deepEqual(findSecretsInLines(entries, '.env.example'), [
    { line: 7, detector: 'assigned secret', name: 'A_PASSWORD' }, { line: 12, detector: 'assigned secret', name: 'C_PASSWORD' }]);
});

test('URL password: the user part holds no slash, the last @ ends the userinfo, a nested scheme, ? and # end the span', () => {
  const value = secretShaped('password');
  assert.deepEqual(detectors(`see https://example.com/a/b:${value}@c.example\n`, 'notes.md'), []);
  assert.deepEqual(detectors(`u = postgres://app:pass@${value}@db/app\n`, 'app/db.py'), ['password in a URL']);
  assert.deepEqual(detectors(`r = https://x.example/r/http://user:${value}@db/app\n`, 'app/db.py'), ['password in a URL']);
  assert.deepEqual(detectors(`r = https://host.example?u=a:${value}@b.example\n`, 'notes.md'), []);
  assert.deepEqual(detectors(`r = https://host.example#u=a:${value}@b.example\n`, 'notes.md'), []);
});

test('Microsoft and Google secrets have a minimum length and a prefix of three characters', () => {
  const microsoft = (count) => 'aB3' + '4Q' + '~' + 'x'.repeat(count);
  assert.deepEqual(detectors(`x ${microsoft(31)} y\n`, 'notes.md'), ['Microsoft client secret']);
  assert.deepEqual(detectors(`x ${microsoft(34)} y\n`, 'notes.md'), ['Microsoft client secret']);
  assert.deepEqual(detectors(`x ${microsoft(30)} y\n`, 'notes.md'), []);
  assert.deepEqual(detectors(`x aB4Q~${'x'.repeat(33)} y\n`, 'notes.md'), []);
  assert.deepEqual(detectors(`x ${'GOCSPX' + '-' + 'a'.repeat(28)} y\n`, 'notes.md'), ['Google client secret']);
  assert.deepEqual(detectors(`x ${'GOCSPX' + '-' + 'a'.repeat(27)} y\n`, 'notes.md'), []);
});

test('a GitHub secret needs github and secret in the name', () => {
  const hex = secretShaped('github40');
  assert.deepEqual(detectors(`a_secret=${hex}\n`, 'notes.md'), []);
  assert.deepEqual(detectors(`github_password=${hex}\n`, 'notes.md'), []);
});

test('comparison operators are not assignments; a name is read at most 128 characters back', () => {
  const value = secretShaped('password');
  for (const op of ['==', '!=', '<=', '>=']) assert.deepEqual(detectors(`if a_secret ${op} ${value}\n`, 'run.sh'), [], op);
  assert.equal(findSecrets('n'.repeat(200) + `_password=${value}\n`, '.env')[0].name.length, 128);
});

test('a ";" starts a comment in an .ini file only', () => {
  assert.deepEqual(detectors('; password: correct horse battery staple\n', 'app.ini'), []);
  assert.deepEqual(detectors('; password: correct horse battery staple\n', 'app.cfg'), ['assigned secret']);
});

test('a Dockerfile ENV line with spaces around "=" or a quoted value', () => {
  assert.deepEqual(detectors('ENV APP_PASSWORD = dev-password-1\n', 'Dockerfile'), []);
  assert.deepEqual(detectors('ENV APP_PASSWORD "dev-password-1"\n', 'Dockerfile'), []);
  assert.deepEqual(detectors(`ENV APP_PASSWORD "${secretShaped('password')}"\n`, 'Dockerfile'), ['assigned secret']);
});

test('each clear-reference form passes inside a longer value', () => {
  for (const value of ['pre-${VAR}-post', 'a{{x}}b-long', 'abc%X%def123', '$VAR/extra-long', 'prefix-xxx-suffix', 'ab-todo-cd9',
    'ab-redacted-9', 'q9-your_name', 'q9-your-name', 'use secret manager 9', 'k9-' + 'placeholder' + '-Z', 'k9.' + 'changeme' + '.Zq', 'k9-' + 'change-me' + '-Zq',
    'pre<x>post9', 'k3Jd-example-Zq']) {
    assert.equal(isPlaceholder(value), false, value);
    assert.equal(isClearReference(value), true, value);
    assert.deepEqual(detectors(`A_PASSWORD=${value}\n`, '.env.example'), [], value);
  }
});

const CLEAR_PASS = ['see the vault', 'read from the env var', 'your_password_here', 'xxxx-xxxx', 'changeme123', 'EXAMPLE_KEY',
  'todo: set me', 'stored in the secret manager', '<one real token>', '${DB_PASSWORD}', 'example2', 'change-me-now', 'Change_Me9',
  'use/the/vault', 'XXX'];
const CLEAR_REFUSE = ['Kq4xXx4gtfcO7%', 'aTodo9QzLm2!', 'vaultK3y9xQ!pz', 'myexamplePa55w0rd', 'correct horse battery staple',
  'k9placeholderZ', 'k9changemeZq', 'k9change-meZq', 'Qz-xx-Lm29!', 'Kq9-your', 'secretmanagerK9!', 'env-varK9x2!', 'xxyxx-Kq9!'];

test('a clear word counts only as a whole token of the value (P2)', () => {
  for (const value of CLEAR_PASS) assert.equal(isClearReference(value), true, value);
  for (const value of CLEAR_REFUSE) assert.equal(isClearReference(value), false, value);
});

test('a value under a secret name is passed or reported by the same whole-token rule (P2)', () => {
  for (const value of CLEAR_PASS) assert.deepEqual(detectors(`A_PASSWORD=${value}
`, '.env.example'), [], value);
  for (const value of CLEAR_REFUSE) {
    if (isPlaceholder(value)) continue;
    assert.deepEqual(detectors(`A_PASSWORD=${value}
`, '.env.example'), ['assigned secret'], value);
  }
});

test('20000 generated passwords are all reported on a settings line (P2)', () => {
  for (let i = 0; i < 20000; i += 1) {
    const value = secretShaped('password');
    assert.deepEqual(detectors(`A_PASSWORD=${value}
`, '.env.example'), ['assigned secret'], value);
  }
});

test('a typed declaration does not hide the value: Python, TypeScript and Kotlin (S2)', () => {
  const value = secretShaped('password');
  const hex = secretShaped('github40');
  for (const [line, path] of [[`db_password: str = "${value}"`, 'app/settings.py'], [`const apiKey: string = "${value}";`, 'src/app/env.ts'],
    [`val password: String = "${value}"`, 'src/Main.kt'], [`password: Optional[str] = "${value}"`, 'app/settings.py'],
    [`const apiKey: string | undefined = "${value}";`, 'src/app/env.ts'], [`api_secret: str = "${hex}"`, 'app/settings.py'],
    [`secret_key: str='${value}'`, 'app/settings.py']]) {
    assert.deepEqual(detectors(line + '\n', path), ['assigned secret'], line);
  }
  for (const line of ['db_password: str = "changeme"', 'db_password: str = "<your password>"', 'const apiKey: string = "${API_KEY}";',
    'val password: String = "see the vault"', 'password: str = settings.db_password', 'password: str']) {
    assert.deepEqual(detectors(line + '\n', 'app/settings.py'), [], line);
  }
});

test('a string prefix, parentheses and a subscript name do not hide a quoted value (S4)', () => {
  const value = secretShaped('password');
  for (const [line, path] of [[`SECRET_KEY = b"${value}"`, 'app/config.py'], [`password = r"${value}"`, 'app/config.py'],
    [`password = f'${value}'`, 'app/config.py'], [`string password = @"${value}";`, 'src/Db.cs'], [`string password = $"${value}";`, 'src/Db.cs'],
    [`password = ("${value}")`, 'app/config.py'], [`password = rb"${value}"`, 'app/config.py'],
    [`os.environ["DB_PASSWORD"] = "${value}"`, 'app/config.py'], [`settings['api_key'] = '${value}'`, 'app/config.py'],
    [`config[ "client_secret" ] = "${value}"`, 'app/config.py']]) {
    assert.deepEqual(detectors(line + '\n', path), ['assigned secret'], line);
  }
  for (const line of ['SECRET_KEY = b"changeme"', 'password = f"{settings.db_password}"', 'password = ("<your password>")', 'password = ("${DB_PASSWORD}")',
    'os.environ["DB_PASSWORD"] = "changeme"', "settings['api_key'] = 'see the vault'", 'values[0] = "Kq9xLm2Zp4!x7Rt"', 'string password = @"hunter22";']) {
    assert.deepEqual(detectors(line + '\n', 'app/config.py'), [], line);
  }
});

test('a settings value that starts with a string-prefix character is read whole, as before (R2)', () => {
  const value = 'f' + String.fromCharCode(39) + 'W]9nO%d';
  for (const [line, path] of [['PASSWORD=' + value, '.env'], ['db_password: ' + value, 'config/app.yaml'], ['PASSWORD=R' + String.fromCharCode(34) + 'g|' + String.fromCharCode(34) + '3x|%ox>j:', '.env']]) {
    assert.deepEqual(detectors(line + '\n', path), ['assigned secret'], line);
  }
});
