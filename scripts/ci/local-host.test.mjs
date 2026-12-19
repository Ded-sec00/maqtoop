import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const hostDir = path.join(repoRoot, 'apps/desktop/Maqtoop.LocalHost');
const issPath = path.join(repoRoot, 'scripts/release/maqtoop-local-suite.iss');
const slnxPath = path.join(repoRoot, 'apps/desktop/Maqtoop.Desktop.slnx');
const buildScriptPath = path.join(repoRoot, 'scripts/release/build-demo-installers.ps1');

test('Maqtoop.LocalHost is included in Maqtoop.Desktop.slnx', () => {
  const slnx = fs.readFileSync(slnxPath, 'utf8');
  assert.match(slnx, /Maqtoop\.LocalHost\/Maqtoop\.LocalHost\.csproj/);
});

test('LocalHostCoordinator avoids unsafe patterns and clears NODE_OPTIONS/NODE_PATH', () => {
  const src = fs.readFileSync(path.join(hostDir, 'LocalHostCoordinator.cs'), 'utf8');
  assert.doesNotMatch(src, /local-runtime\.json/);
  assert.doesNotMatch(src, /taskkill/i);
  assert.doesNotMatch(src, /UseShellExecute\s*=\s*true/);
  assert.match(src, /CreateNoWindow\s*=\s*true/);
  assert.match(src, /Environment\.Remove\("NODE_OPTIONS"\)/);
  assert.match(src, /Environment\.Remove\("NODE_PATH"\)/);
  assert.match(src, /\/readyz/);
  assert.match(src, /43651/);
  assert.match(src, /43652/);
  assert.match(src, /MAQTOOP_LOCAL_DEMO_HOME/);
  assert.match(src, /HostState\.PortOccupied/);
});

test('App enforces per-user single instance using SID', () => {
  const src = fs.readFileSync(path.join(hostDir, 'App.xaml.cs'), 'utf8');
  assert.match(src, /WindowsIdentity\.GetCurrent/);
  assert.match(src, /Local\\Maqtoop\.LocalHost\./);
  assert.match(src, /Noto Sans Arabic/);
});

test('MainWindow is RTL Arabic, uses reference palette, and keeps destructive actions in secondary menu', () => {
  const xaml = fs.readFileSync(path.join(hostDir, 'MainWindow.xaml'), 'utf8');
  const appXaml = fs.readFileSync(path.join(hostDir, 'App.xaml'), 'utf8');
  assert.match(xaml, /FlowDirection="RightToLeft"/);
  assert.match(xaml, /مركز اتصال مقطوب/);
  assert.match(xaml, /فتح الإدارة/);
  assert.match(xaml, /فتح التاجر/);
  assert.match(xaml, /تفاصيل الاتصال/);
  assert.match(xaml, /ContextMenu x:Name="MoreMenu"/);
  assert.match(xaml, /إيقاف آمن/);
  assert.match(appXaml, /#E60022/i);
  assert.match(appXaml, /#AB142A/i);
  assert.match(appXaml, /#08794C/i);
  assert.match(appXaml, /#A4520B/i);
});

test('Inno local suite installs Host, Admin, Merchant siblings with lowest privilege and preserves data', () => {
  const iss = fs.readFileSync(issPath, 'utf8');
  assert.match(iss, /PrivilegesRequired=lowest/);
  assert.match(iss, /ArchitecturesAllowed=x64compatible/);
  assert.match(iss, /DestDir:\s*"\{app\}\\Host"/);
  assert.match(iss, /DestDir:\s*"\{app\}\\Admin"/);
  assert.match(iss, /DestDir:\s*"\{app\}\\Merchant"/);
  assert.match(iss, /DestDir:\s*"\{app\}\\Host\\dotnet"/);
  assert.match(iss, /DestDir:\s*"\{app\}\\Admin\\runtime"/);
  assert.match(iss, /مركز اتصال مقطوب/);
  assert.match(iss, /إدارة مقطوب/);
  assert.match(iss, /تاجر مقطوب/);
  assert.match(iss, /StopLocalDemo/);
  assert.doesNotMatch(iss, /netsh\s+advfirewall/i);
  assert.doesNotMatch(iss, /sc\s+create/i);
});

test('build-demo-installers publishes LocalHost for -LocalSuite', () => {
  const ps1 = fs.readFileSync(buildScriptPath, 'utf8');
  assert.match(ps1, /LocalHost/);
  assert.match(ps1, /Maqtoop-Local-Suite-x64/);
});

test('local-demo surfaces MIGRATION_FAILED, stage script includes ops modules, and desktop demo allows merchant workspace', () => {
  const localDemo = fs.readFileSync(path.join(repoRoot, 'backend/local-demo.mjs'), 'utf8');
  assert.match(localDemo, /new DemoError\('MIGRATION_FAILED'/);
  assert.match(localDemo, /'MIGRATION_FAILED'/);

  const stagePs1 = fs.readFileSync(path.join(repoRoot, 'scripts/release/stage-demo-runtime.ps1'), 'utf8');
  assert.match(stagePs1, /'backup\.mjs'/);
  assert.match(stagePs1, /'ops-routes\.mjs'/);

  const serverJs = fs.readFileSync(path.join(repoRoot, 'backend/server.mjs'), 'utf8');
  assert.match(serverJs, /workspace\\\//);
  assert.match(serverJs, /notifications\\\/read\$/);
  assert.match(serverJs, /createOpsRoutes/);
});
