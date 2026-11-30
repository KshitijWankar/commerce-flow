import { readFileSync, mkdirSync, copyFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const web = path.join(root, 'src/CommerceFlow.Web');
const source = path.join(web, 'node_modules/@microsoft/signalr');
const json = p => JSON.parse(readFileSync(p, 'utf8'));
const declared = json(path.join(web, 'package.json'));
const installed = json(path.join(source, 'package.json'));
const locked = json(path.join(web, 'package-lock.json')).packages['node_modules/@microsoft/signalr'];
const licenseDir = path.join(root, 'third-party/signalr', installed.version);
const reviewed = json(path.join(licenseDir, 'provenance.json'));
if (installed.name !== '@microsoft/signalr' || reviewed.package !== installed.name ||
    installed.version !== declared.dependencies[installed.name] || installed.version !== locked.version ||
    installed.version !== reviewed.version || installed.license !== 'MIT' || locked.license !== 'MIT' || reviewed.license !== 'MIT' ||
    installed.repository.url !== reviewed.repository || locked.integrity !== reviewed.integrity ||
    reviewed.source !== `https://raw.githubusercontent.com/dotnet/aspnetcore/v${installed.version}/LICENSE.txt`) throw Error('SignalR provenance mismatch');
const license = path.join(licenseDir, 'LICENSE.txt');
const normalized = readFileSync(license, 'utf8').replaceAll('\r\n', '\n');
if (createHash('sha256').update(normalized).digest('hex').toUpperCase() !== reviewed.licenseSha256) throw Error('License checksum mismatch');
if (!readFileSync(path.join(source, 'src/HubConnection.ts'), 'utf8').split('\n').slice(0, 2).join('\n').includes('The .NET Foundation licenses this file to you under the MIT license.')) throw Error('Source attribution mismatch');
const destination = path.join(web, 'wwwroot/vendor/signalr');
mkdirSync(destination, { recursive: true });
for (const [from, name] of [[license, 'LICENSE.txt'], [path.join(source, 'dist/browser/signalr.min.js'), 'signalr.min.js']]) {
    const to = path.join(destination, name); copyFileSync(from, to);
    if (!readFileSync(from).equals(readFileSync(to))) throw Error('Asset copy mismatch');
}
console.log(`Verified SignalR ${installed.version} bundle and authentic MIT license.`);
