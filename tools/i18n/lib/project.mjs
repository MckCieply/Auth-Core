// One project opened once per command: the config, its units, the lock, the glossaries, and each document read once.
import { loadConfig } from './config.mjs';
import { createFileCache, listUnits } from './units.mjs';
import { readLock } from './lock.mjs';
import { loadGlossaries } from './kb.mjs';
import { readDocument } from './blocks.mjs';

export function openProject(configPath) {
  const config = loadConfig(configPath);
  const cache = createFileCache();
  const { units, problems } = listUnits(config, cache);
  const docs = new Map();
  const doc = (file) => {
    if (!docs.has(file)) {
      const text = cache.text(file);
      docs.set(file, text === null ? null : readDocument(text));
    }
    return docs.get(file);
  };
  return {
    config,
    cache,
    units,
    sourceProblems: problems,
    lock: readLock(config.lock),
    byId: new Map(units.map((unit) => [unit.id, unit])),
    doc,
    glossary: loadGlossaries(config),
  };
}
