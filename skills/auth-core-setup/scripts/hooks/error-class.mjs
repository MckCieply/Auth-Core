// The class of an error for a failure line (spec 0014): its code, name or constructor name, never its message, because Node's
// messages quote the input. Imports nothing; project.mjs imports it, and both entries load it with a dynamic import.

/** The code, name or constructor name of an error, never its message. */
export function errorClass(error) {
  if (error === null || (typeof error !== 'object' && typeof error !== 'function')) return 'Error';
  for (const candidate of [error.code, error.name, error.constructor?.name]) {
    if (typeof candidate === 'string' && /^[A-Za-z0-9_]{1,64}$/.test(candidate)) return candidate;
  }
  return 'Error';
}
