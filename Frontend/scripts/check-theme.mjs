// Docs/38 D8. Raw hex belongs in _theme.scss (the brand color lives there).
// Everywhere else a hex is legal only as the fallback of a one-level var().
// The dead CoreUI v4 classes are `bg-light-*` (bg-light-success, …).
// The live v5 utilities `bg-light` and `text-bg-light` must not match.
// There is no CI runner in this repo; run with `yarn check-theme`.

import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const src = join(dirname(fileURLToPath(import.meta.url)), '..', 'src');
const hex = /#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})\b/g;
const varCall = /var\([^()]*\)/g;
const deadBackground = /(?<![A-Za-z0-9-])bg-light-/;

const findings = [];

function walk(dir) {
  const files = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) files.push(...walk(path));
    else files.push(path);
  }
  return files;
}

function display(path) {
  return relative(join(src, '..'), path).split(sep).join('/');
}

function withoutComments(text) {
  const lines = [];
  let inBlock = false;
  for (const raw of text.split(/\r?\n/)) {
    let out = '';
    let i = 0;
    while (i < raw.length) {
      if (inBlock) {
        const end = raw.indexOf('*/', i);
        if (end < 0) {
          i = raw.length;
          break;
        }
        i = end + 2;
        inBlock = false;
        continue;
      }
      if (raw.startsWith('/*', i)) {
        inBlock = true;
        i += 2;
        continue;
      }
      // `//` starts a comment; `https://` does not.
      if (raw.startsWith('//', i) && raw[i - 1] !== ':') break;
      out += raw[i];
      i++;
    }
    lines.push(out);
  }
  return lines;
}

function underIcons(path) {
  return path.split(sep).includes('@icons');
}

for (const path of walk(src)) {
  const name = path.slice(path.lastIndexOf(sep) + 1);
  const text = readFileSync(path, 'utf8');
  const lines = withoutComments(text);

  if (name.endsWith('.scss') && !name.endsWith('_theme.scss') && !underIcons(path)) {
    lines.forEach((line, index) => {
      const bare = line.replace(varCall, '');
      for (const match of bare.matchAll(hex)) {
        findings.push(`${display(path)}:${index + 1}: raw hex ${match[0]}`);
      }
    });
  }

  const styleSource = /\.(html|scss|ts)$/.test(name) && !name.endsWith('.spec.ts');
  if (styleSource) {
    lines.forEach((line, index) => {
      if (deadBackground.test(line)) {
        findings.push(`${display(path)}:${index + 1}: dead class bg-light-*`);
      }
    });
  }
}

if (findings.length > 0) {
  console.error(findings.join('\n'));
  process.exit(1);
}
