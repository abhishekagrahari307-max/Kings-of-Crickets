const esbuild = require('esbuild');
const fs = require('node:fs');
const path = require('node:path');
const result = esbuild.buildSync({
  absWorkingDir: __dirname,
  entryPoints: ['ground3d.js'],
  bundle: true,
  minify: true,
  format: 'iife',
  legalComments: 'eof',
  write: false,
});
// Shader template strings contain harmless trailing spaces; normalize the artifact for Git.
const output = result.outputFiles[0].text.replace(/[\t ]+$/gm, '');
fs.writeFileSync(path.join(__dirname, 'ground3d.bundle.js'), output);
console.log('Built ground3d.bundle.js (' + Math.round(Buffer.byteLength(output) / 1024) + ' KiB)');
