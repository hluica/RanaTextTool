#!/usr/bin/env bash
# Validates package identity, metadata, contents, and resolved dependency versions.
set -euo pipefail

fail() {
  printf '::error::%s\n' "$*" >&2
  exit 1
}

package_path="${1:?usage: verify-package.sh <path-to-nupkg> [expected-version] [expected-commit]}"
[[ -f "$package_path" ]] || fail "Package file was not found: $package_path"

if [[ -n "${2:-}" ]]; then
  expected_version="$2"
else
  [[ -f RanaTextTool.csproj ]] || fail "RanaTextTool.csproj was not found; pass the expected version explicitly."
  expected_version="$(sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' RanaTextTool.csproj | head -n 1 | tr -d '[:space:]')"
fi
[[ -n "$expected_version" ]] || fail "Could not determine the expected package version."

expected_commit="${3:-${GITHUB_SHA:-}}"
if [[ -z "$expected_commit" ]]; then
  expected_commit="$(git rev-parse HEAD 2>/dev/null || true)"
fi
[[ "$expected_commit" =~ ^[0-9a-f]{40}$ ]] || fail "Expected commit must be a 40-character lowercase Git SHA; got '$expected_commit'."
if [[ -n "${GITHUB_SHA:-}" && "$expected_commit" != "$GITHUB_SHA" ]]; then
  fail "Expected commit '$expected_commit' does not match GITHUB_SHA '$GITHUB_SHA'."
fi
if head_commit="$(git rev-parse HEAD 2>/dev/null)" && [[ "$head_commit" != "$expected_commit" ]]; then
  fail "Expected commit '$expected_commit' does not match git HEAD '$head_commit'."
fi

python3 - "$package_path" "$expected_version" "$expected_commit" <<'PY'
import json
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

package_path, expected_version, expected_commit = sys.argv[1:4]

def fail(message):
    print(f'::error::{message}', file=sys.stderr)
    raise SystemExit(1)

def local_name(tag):
    return tag.rsplit('}', 1)[-1]

def child(parent, name):
    for node in list(parent):
        if local_name(node.tag) == name:
            return node
    return None

try:
    archive = zipfile.ZipFile(package_path)
except zipfile.BadZipFile as exc:
    fail(f'Package is not a valid zip archive: {exc}')

with archive:
    bad_member = archive.testzip()
    if bad_member is not None:
        fail(f'Package member failed CRC validation: {bad_member}')
    names = archive.namelist()
    name_set = set(names)
    lower_names = [name.lower() for name in names]

    for required in ('LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.md'):
        if required not in name_set:
            fail(f'Package root is missing required file: {required}')
        if archive.getinfo(required).file_size == 0:
            fail(f'Package file is empty: {required}')
    for required in (
        'tools/net10.0/any/DotnetToolSettings.xml',
        'tools/net10.0/any/RanaTextTool.dll',
        'tools/net10.0/any/RanaTextTool.deps.json',
        'tools/net10.0/any/RanaTextTool.runtimeconfig.json',
    ):
        if required not in name_set:
            fail(f'Package is missing required tool file: {required}')

    forbidden_suffixes = (
        '.pfx', '.snk', '.key', '.pem', '.p12', '.user', '.suo',
        '.cs', '.csproj', '.sln', '.slnx',
    )
    forbidden_basenames = {
        '.ds_store', 'thumbs.db', 'global.json', 'packages.lock.json',
        'nuget.config', '.gitignore', '.gitattributes',
    }
    for original, name in zip(names, lower_names):
        basename = name.rsplit('/', 1)[-1]
        if name.endswith(forbidden_suffixes):
            fail(f'Package must not contain forbidden file: {original}')
        if basename in forbidden_basenames:
            fail(f'Package must not contain repository or local file: {original}')
        for marker in ('.docs-local', '.dotnet-cli-home', '.nuget', '.github/', '.git/', '/.git/'):
            if marker in '/' + name:
                fail(f'Package contains local-only or repository metadata: {original}')
        if original.startswith('tests/') or '/tests/' in original or 'RanaTextTool.Tests' in original:
            fail('Package contains repository-only or test files.')
        if original.startswith(('bin/', 'obj/', 'nupkg/')) or '/bin/' in original or '/obj/' in original:
            fail(f'Package contains build output paths: {original}')

    nuspec_names = [name for name in names if name.lower().endswith('.nuspec') and '/' not in name]
    if len(nuspec_names) != 1:
        fail(f'Expected exactly one root nuspec, found {len(nuspec_names)}.')
    nuspec_name = nuspec_names[0]
    try:
        root = ET.fromstring(archive.read(nuspec_name))
    except ET.ParseError as exc:
        fail(f'Could not parse {nuspec_name}: {exc}')
    metadata = child(root, 'metadata')
    if metadata is None:
        fail('Nuspec has no metadata element.')

    expected = {
        'id': 'RanaTextTool',
        'version': expected_version,
        'authors': 'hluica',
        'description': '批量规范化文本文件并执行完全本地的简繁转换：空白与不可视字符清理、全角字母数字转半角、符号、省略号与连续百分号替换、简繁双向转换、行区间、编码保持和 diff 预览。',
        'projectUrl': 'https://github.com/hluica/RanaTextTool',
        'readme': 'README.md',
    }
    for field, wanted in expected.items():
        node = child(metadata, field)
        actual = (node.text or '').strip() if node is not None else ''
        if actual != wanted:
            fail(f'Nuspec metadata {field} is {actual!r}; expected {wanted!r}.')

    license_node = child(metadata, 'license')
    if license_node is None or (license_node.text or '').strip() != 'MIT' or license_node.attrib.get('type') != 'expression':
        fail('Nuspec must declare <license type="expression">MIT</license>.')

    package_type = None
    package_types = child(metadata, 'packageTypes')
    if package_types is not None:
        package_type = child(package_types, 'packageType')
    if package_type is None or package_type.attrib.get('name') != 'DotnetTool':
        fail('Nuspec must declare packageType DotnetTool.')

    repository = child(metadata, 'repository')
    if repository is None:
        fail('Nuspec is missing repository metadata.')
    if repository.attrib.get('url') != 'https://github.com/hluica/RanaTextTool.git':
        fail(f'Nuspec repository URL is {repository.attrib.get("url")!r}.')
    if repository.attrib.get('type') != 'git':
        fail(f'Nuspec repository type is {repository.attrib.get("type")!r}; expected git.')
    actual_commit = repository.attrib.get('commit', '')
    if not re.fullmatch(r'[0-9a-f]{40}', actual_commit):
        fail(f'Nuspec repository commit is not a 40-character lowercase SHA: {actual_commit!r}.')
    if actual_commit != expected_commit:
        fail(f'Nuspec repository commit {actual_commit} does not equal build commit {expected_commit}.')

    try:
        tool_settings = ET.fromstring(archive.read('tools/net10.0/any/DotnetToolSettings.xml'))
    except ET.ParseError as exc:
        fail(f'Could not parse DotnetToolSettings.xml: {exc}')
    commands = [node for node in tool_settings.iter() if local_name(node.tag) == 'Command']
    if len(commands) != 1 or commands[0].attrib.get('Name') != 'RanaTextTool' or commands[0].attrib.get('EntryPoint') != 'RanaTextTool.dll':
        fail('DotnetToolSettings.xml must expose exactly the RanaTextTool command pointing at RanaTextTool.dll.')

    try:
        runtime_config = json.loads(archive.read('tools/net10.0/any/RanaTextTool.runtimeconfig.json'))
    except Exception as exc:
        fail(f'Could not parse RanaTextTool.runtimeconfig.json: {exc}')
    if runtime_config.get('runtimeOptions', {}).get('tfm') != 'net10.0':
        fail('RanaTextTool.runtimeconfig.json must target net10.0.')

    try:
        deps = json.loads(archive.read('tools/net10.0/any/RanaTextTool.deps.json'))
    except Exception as exc:
        fail(f'Could not parse RanaTextTool.deps.json: {exc}')

    package_keys = set()
    for section in ('targets', 'libraries'):
        for target in deps.get(section, {}).values():
            if isinstance(target, dict):
                package_keys.update(key for key in target if '/' in key)

    required_packages = {
        'DiffPlex': '1.9.0',
        'Microsoft.Extensions.DependencyInjection': '10.0.14',
        'Microsoft.Extensions.DependencyInjection.Abstractions': '10.0.14',
        'NaturalSort.Extension': '4.4.1',
        'OpenccNetLib': '1.8.0',
        'Spectre.Console': '0.57.2',
        'Spectre.Console.Ansi': '0.57.2',
        'Spectre.Console.Cli': '0.57.2',
        'System.Formats.Cbor': '8.0.2',
        'ZstdSharp.Port': '0.9.1',
        'RanaTextTool': expected_version,
    }
    for package_id, version in required_packages.items():
        key = f'{package_id}/{version}'
        if key not in package_keys:
            fail(f'Dependency file is missing {key}.')
        other_versions = sorted(key for key in package_keys if key.startswith(package_id + '/') and key != f'{package_id}/{version}')
        if other_versions:
            fail(f'Dependency file contains unexpected versions for {package_id}: {other_versions}')

print(f'Package {package_path} verified: id=RanaTextTool version={expected_version} commit={expected_commit}.')
PY
