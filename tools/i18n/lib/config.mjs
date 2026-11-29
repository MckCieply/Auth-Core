// The config of a project (spec 0019, "Config"): read, validated strictly, every path made absolute. `root` is relative to the
// config file's folder; every other path is relative to `root`. A relative config path resolves against process.cwd().
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { normalise } from './text.mjs';

const TOP_KEYS = ['project', 'root', 'source', 'targets', 'kb', 'lock', 'glossary', 'lessons', 'style', 'memory', 'memoryFrom',
  'ownerLocales', 'models', 'sets'];
const REQUIRED_KEYS = ['project', 'root', 'source', 'targets', 'lock', 'sets'];
const TEXT_KEYS = ['project', 'root', 'source', 'lock', 'kb', 'glossary', 'lessons', 'style', 'memory'];
const DOCUMENT_KEYS = ['name', 'kind', 'source', 'target', 'include', 'exclude', 'frontMatter', 'props', 'linkBase'];
const CATALOG_KEYS = ['name', 'kind', 'source', 'target', 'maxLength'];
const MODEL_ROLES = ['translator', 'reviewer'];
const SET_NAME = /^[A-Za-z0-9_-]+$/;
export const LOCALE = /^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$/;

export function loadConfig(configPath) {
  const file = resolve(configPath);
  let text;
  try {
    text = readFileSync(file, 'utf8');
  } catch (error) {
    throw new Error(`${file}: cannot read the config (${error.code})`);
  }
  let raw;
  try {
    raw = JSON.parse(normalise(text));
  } catch (error) {
    throw new Error(`${file}: the config is not JSON (${error.message})`);
  }
  let sets;
  try {
    sets = validate(raw);
  } catch (error) {
    throw new Error(`${file}: ${error.message}`);
  }
  const root = resolve(dirname(file), raw.root);
  const at = (rel) => (rel === undefined ? null : resolve(root, rel));
  return {
    file,
    project: raw.project,
    root,
    source: raw.source,
    targets: [...raw.targets],
    kb: at(raw.kb),
    lock: at(raw.lock),
    glossary: at(raw.glossary),
    lessons: at(raw.lessons),
    style: at(raw.style),
    memory: at(raw.memory),
    memoryFrom: (raw.memoryFrom ?? []).map(at),
    ownerLocales: [...(raw.ownerLocales ?? [])],
    models: { ...(raw.models ?? {}) },
    sets,
  };
}

export function abs(config, rel) {
  return resolve(config.root, rel);
}

export function targetOf(set, locale) {
  return set.target.replaceAll('{locale}', locale);
}

function isObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function isText(value) {
  return typeof value === 'string' && value.length > 0;
}

function isTextList(value) {
  return Array.isArray(value) && value.every(isText);
}

function validate(raw) {
  if (!isObject(raw)) throw new Error('the config must be a JSON object');
  for (const key of Object.keys(raw)) if (!TOP_KEYS.includes(key)) throw new Error(`unknown key "${key}"`);
  for (const key of REQUIRED_KEYS) if (!(key in raw)) throw new Error(`the key "${key}" is required`);
  for (const key of TEXT_KEYS) if (key in raw && !isText(raw[key])) throw new Error(`"${key}" must be a non-empty string`);
  if (!LOCALE.test(raw.source)) throw new Error(`"${raw.source}" is not a locale code`);
  if (!isTextList(raw.targets) || raw.targets.length === 0) throw new Error('"targets" must be a non-empty list of locale codes');
  for (const locale of raw.targets) if (!LOCALE.test(locale)) throw new Error(`"${locale}" is not a locale code`);
  if (new Set(raw.targets).size !== raw.targets.length) throw new Error('"targets" lists a locale twice');
  if (raw.targets.includes(raw.source)) throw new Error(`the source "${raw.source}" cannot be a target`);
  if ('memoryFrom' in raw && !isTextList(raw.memoryFrom)) throw new Error('"memoryFrom" must be a list of non-empty strings');
  if ('ownerLocales' in raw) {
    if (!isTextList(raw.ownerLocales)) throw new Error('"ownerLocales" must be a list of locale codes');
    if (new Set(raw.ownerLocales).size !== raw.ownerLocales.length) throw new Error('"ownerLocales" lists a locale twice');
    for (const locale of raw.ownerLocales) {
      if (!raw.targets.includes(locale)) throw new Error(`"ownerLocales" names "${locale}", which is not a target`);
    }
  }
  if ('models' in raw) {
    if (!isObject(raw.models)) throw new Error('"models" must be a JSON object');
    for (const [role, model] of Object.entries(raw.models)) {
      if (!MODEL_ROLES.includes(role)) throw new Error(`unknown model role "${role}"`);
      if (!isText(model)) throw new Error(`"models.${role}" must be a non-empty string`);
    }
  }
  if (!Array.isArray(raw.sets) || raw.sets.length === 0) throw new Error('"sets" must be a non-empty list');
  const names = new Set();
  return raw.sets.map((set) => validateSet(set, names));
}

function validateSet(set, names) {
  if (!isObject(set)) throw new Error('every set must be a JSON object');
  if (!isText(set.name) || !SET_NAME.test(set.name)) {
    throw new Error(`the set name ${JSON.stringify(set.name)} may hold only letters, digits, "-" and "_"`);
  }
  if (names.has(set.name)) throw new Error(`the set name "${set.name}" is used twice`);
  names.add(set.name);
  const where = `set "${set.name}": `;
  if (set.kind !== 'document' && set.kind !== 'catalog') throw new Error(`${where}"kind" must be "document" or "catalog"`);
  const allowed = set.kind === 'document' ? DOCUMENT_KEYS : CATALOG_KEYS;
  for (const key of Object.keys(set)) if (!allowed.includes(key)) throw new Error(`${where}unknown key "${key}"`);
  for (const key of ['source', 'target']) if (!isText(set[key])) throw new Error(`${where}"${key}" must be a non-empty string`);
  if (!set.target.includes('{locale}')) throw new Error(`${where}"target" must contain {locale}`);
  const out = {
    name: set.name,
    kind: set.kind,
    source: set.source,
    target: set.target,
    include: ['**/*'],
    exclude: [],
    frontMatter: [],
    props: {},
    linkBase: null,
    maxLength: null,
  };
  if (set.kind === 'document') {
    for (const key of ['include', 'exclude', 'frontMatter']) {
      if (!(key in set)) continue;
      if (!isTextList(set[key])) throw new Error(`${where}"${key}" must be a list of non-empty strings`);
      out[key] = [...set[key]];
    }
    if ('props' in set) {
      if (!isObject(set.props) || !Object.values(set.props).every(isTextList)) {
        throw new Error(`${where}"props" must map tag names to lists of prop names`);
      }
      out.props = Object.fromEntries(Object.entries(set.props).map(([tag, props]) => [tag, [...props]]));
    }
    if ('linkBase' in set) {
      if (!isText(set.linkBase) || !set.linkBase.startsWith('/') || !set.linkBase.endsWith('/')) {
        throw new Error(`${where}"linkBase" must start and end with "/"`);
      }
      out.linkBase = set.linkBase;
    }
  } else if ('maxLength' in set) {
    if (!Number.isInteger(set.maxLength) || set.maxLength < 1) throw new Error(`${where}"maxLength" must be a positive whole number`);
    out.maxLength = set.maxLength;
  }
  return out;
}
