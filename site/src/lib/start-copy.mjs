// The two Start page values that are not copy (spec 0019, Copy catalogs): the quickstart link and the YAML of step 1.
// Everything the Start page says is in src/copy/<code>.json, under start.
export const QUICKSTART_URL = 'https://github.com/MckCieply/Auth-Core/blob/main/README.md#how-to-use-it';

export const STEP_YAML = [
  'permissions: [documents:read, documents:write, documents:approve]',
  'default_roles:',
  '  admin: ["*"]',
  '  user: [documents:read, documents:write]',
].join('\n');
