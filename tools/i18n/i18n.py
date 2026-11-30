#!/usr/bin/env python3
"""
Translation tool for OHM Bench (docs/translation.md). No Roslyn, no packages:
a small C# tokenizer is enough to find the texts.

  python tools/i18n/i18n.py template            write Resources/Lang/en-template.json
  python tools/i18n/i18n.py check [xx ...]      missing, unused and broken entries per language
  python tools/i18n/i18n.py coverage [-v]       how much of the UI text goes through Tr, per file
  python tools/i18n/i18n.py untranslated FILE   the literal UI texts in one file not yet in Tr
  python tools/i18n/i18n.py merge xx PART.json  add translated entries from a part file to xx.json

Keys are found in:
  - Tr("..."), TrF("...", ...), TrC("ctx", "..."), TrN(n, "one", "other") in C#;
  - the settings sinks, which translate their own arguments (SettingsPanel):
    AddCategory, AddSection, AddToggle, AddChoice (and its options), AddButton,
    AddInfo, AddEditor, KeywordsForLastRow, ResetSummary = and Keywords =;
  - t("..."), tf("...", ...), tn(n, "one", "other") and data-i18n="..."
    (also data-i18n-title, -aria-label, -placeholder) in Resources/Web
    (the dashboard; served translated as i18n.json).
Adjacent literals joined with + count as one text ("a " + "b").

Exit code of check: 1 when a catalog has a broken entry (placeholders,
repeats, unknown plural forms), so it can run in CI.
"""
import json
import os
import re
import sys
from collections import OrderedDict

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
LANG_DIR = os.path.join(ROOT, 'Resources', 'Lang')
TEMPLATE = os.path.join(LANG_DIR, 'en-template.json')

# Where interface text lives. The sensor engine (Hardware/) mostly is not
# interface text; the files listed here are (reports, verdicts, findings).
UI_GLOBS = [
    'GUI/', 'Program.cs', 'Utilities/HttpServer',
]
UI_LIB = [
    'Hardware/Localization/', 'Hardware/Reports/', 'Hardware/Doctor/', 'Hardware/Health/', 'Hardware/Stress/StressFormat.cs',
    'Hardware/Stress/StressCertificates.cs', 'Hardware/Stress/StressService.cs', 'Hardware/Stress/StressSafety.cs',
    'Hardware/Stress/Benchmarks.cs', 'Hardware/GameLab/Bottleneck.cs', 'Hardware/Energy/EnergyFormat.cs',
    'Hardware/Energy/EnergyReport.cs', 'Hardware/Energy/EnergyReportBuilder.cs', 'Hardware/Energy/Co2Report.cs',
    'Hardware/History/HistoryText.cs', 'Hardware/History/HistoryInsights.cs', 'Hardware/History/ProblemFinder.cs',
    'Hardware/History/TimelineService.cs', 'Hardware/History/TimelineEvent.cs', 'Hardware/Alerts/AlertRules.cs',
    'Hardware/Alerts/AlertEngine.cs', 'Hardware/SensorTypeInfo.cs', 'Hardware/Recording/RecordingReport.cs',
    'Hardware/FanTuner/', 'Hardware/FanSafety/', 'Hardware/Notifications/NotificationSummary.cs',
    'Hardware/Lighting/', 'Hardware/Maintenance/Introduction.cs',
]
SKIP = ['/obj/', '/bin/', 'External/', 'tests/', 'tools/', '.Designer.cs']

TR_CALLS = {'Tr': [0], 'TrF': [0], 'TrC': [0, 1], 'TrN': [1, 2], 'TrNFormat': [1, 2]}
SINK_CALLS = {
    'AddCategory': [1, 2], 'AddSection': [0, 1], 'AddToggle': [0, 1], 'AddChoice': [0, 1, 2],
    'AddButton': [0, 1, 2], 'AddInfo': [0], 'AddEditor': [0, 1], 'KeywordsForLastRow': [0], 'BadgeForLastRow': [0],
    # What's new (Hardware/Maintenance/Introduction.cs): WhatsNew translates them when shown.
    'ReleaseHighlight': [0, 1],
}
SINK_ASSIGN = {'ResetSummary', 'Keywords'}

# Calls whose literal arguments are never interface text.
NOT_UI_CALLS = {
    'Info', 'Warning', 'Error', 'Report', 'Debug', 'WriteLine', 'Assert', 'Fail', 'GetValue', 'SetValue', 'Contains',
    'Remove', 'ContainsKey', 'TryGetValue', 'WriteString', 'WritePropertyName', 'WriteNumber', 'WriteBoolean',
    'WriteStartObject', 'WriteStartArray', 'WriteNull', 'AddHeader', 'Equals', 'StartsWith', 'EndsWith', 'IndexOf',
    'LastIndexOf', 'Replace', 'Split', 'Combine', 'Start', 'GetManifestResourceStream', 'Regex', 'IsMatch', 'Match',
    'Matches', 'ParseExact', 'TryParseExact', 'ToString', 'GetProperty', 'TryGetProperty', 'OpenSubKey', 'CreateSubKey',
    'GetEnvironmentVariable', 'DllImport', 'LoadLibrary', 'GetProcAddress', 'nameof', 'Load', 'Save', 'Append',
    'Exception', 'InvalidOperationException', 'ArgumentException', 'ArgumentNullException', 'FormatException',
    'IOException', 'NotSupportedException', 'ArgumentOutOfRangeException', 'Guid', 'GetType', 'Trim', 'Join',
    'Tag', 'Option', 'BooleanOption', 'UserOption', 'UserRadioGroup', 'Identifier', 'ReportFailed', 'GetString',
    'HasFlag', 'Add_key', 'Mutex', 'EventWaitHandle', 'Property', 'Get', 'Set', 'TrimEnd', 'TrimStart', 'Substring',
    'Concat', 'Uri', 'Write', 'Fixture', 'PersistentSettings', 'LogWarning', 'LogError', 'Log', 'Measure',
    'AppendFormat', 'Key', 'Setting', 'Font', 'FontFamily', 'GetFolderPath', 'ChangeExtension', 'GetFileName',
}
LOGGERS = re.compile(r'(ApplicationLog|NonFatalErrors|Debug|Trace|Console|Logger|log)$')


# ---- tokenizer ---------------------------------------------------------------------------

TOKEN = re.compile(r'''
    (?P<ws>\s+)
  | (?P<lc>//[^\n]*)
  | (?P<bc>/\*.*?\*/)
  | (?P<istr>\$@"(?:[^"]|"")*"|@\$"(?:[^"]|"")*"|\$"(?:[^"\\\n]|\\.)*")
  | (?P<raw>"""(?:.|\n)*?""")
  | (?P<vstr>@"(?:[^"]|"")*")
  | (?P<str>"(?:[^"\\\n]|\\.)*")
  | (?P<chr>'(?:[^'\\\n]|\\.)+')
  | (?P<id>[A-Za-z_][A-Za-z0-9_]*)
  | (?P<num>[0-9][0-9A-Za-z_.]*)
  | (?P<op>=>|==|!=|<=|>=|\+=|\?\?|&&|\|\||[{}()\[\];,.:?+\-*/%<>=!&|^~@#$\\])
''', re.S | re.X)

ESC = {'n': '\n', 't': '\t', 'r': '\r', '"': '"', '\\': '\\', "'": "'", '0': '\0'}


def unescape(tok):
    kind, text = tok
    if kind == 'vstr':
        return text[2:-1].replace('""', '"')
    if kind == 'raw':
        return text[3:-3]
    body = text[1:-1]
    out, i = [], 0
    while i < len(body):
        c = body[i]
        if c == '\\' and i + 1 < len(body):
            n = body[i + 1]
            if n == 'u' and i + 5 < len(body):
                out.append(chr(int(body[i + 2:i + 6], 16)))
                i += 6
                continue
            out.append(ESC.get(n, n))
            i += 2
            continue
        out.append(c)
        i += 1
    return ''.join(out)


def tokenize(src):
    toks = []
    line = 1
    pos = 0
    while pos < len(src):
        m = TOKEN.match(src, pos)
        if not m:
            toks.append(('op', src[pos], line))
            pos += 1
            continue
        kind = m.lastgroup
        text = m.group()
        if kind not in ('ws', 'lc', 'bc'):
            toks.append((kind, text, line))
        elif kind == 'lc' and 'i18n-ignore' in text:
            toks.append(('ignore', text, line))
        line += text.count('\n')
        pos = m.end()
    return toks


class Text:
    __slots__ = ('value', 'file', 'line', 'kind', 'call', 'arg', 'interp')

    def __init__(self, value, file, line, kind, call, arg, interp):
        self.value, self.file, self.line, self.kind, self.call, self.arg, self.interp = value, file, line, kind, call, arg, interp


def read_source(path):
    data = open(path, 'rb').read()
    try:
        return data.decode('utf-8-sig')
    except UnicodeDecodeError:
        # A few old files are Windows-1252.
        return data.decode('cp1252')


def scan_cs(path, rel):
    """Every literal text group with its context: ('key' | 'plural-one' | 'candidate' | 'other')."""
    src = read_source(path)
    toks = tokenize(src)
    ignored_lines = {t[2] for t in toks if t[0] == 'ignore'}
    toks = [t for t in toks if t[0] != 'ignore']
    results = []
    # Stack of (call name, argument index, qualifier) for each open paren/brace/bracket.
    stack = []
    i = 0
    n = len(toks)
    while i < n:
        kind, text, line = toks[i]
        if kind == 'op' and text in '([{':
            name, qual = None, None
            if text == '(' and i > 0 and toks[i - 1][0] == 'id':
                name = toks[i - 1][1]
                if i > 2 and toks[i - 2][1] == '.' and toks[i - 3][0] == 'id':
                    qual = toks[i - 3][1]
                # A generic call: Name<T>(
            elif text == '(' and i > 0 and toks[i - 1][1] == '>':
                j = i - 1
                depth = 0
                while j > 0:
                    if toks[j][1] == '>':
                        depth += 1
                    elif toks[j][1] == '<':
                        depth -= 1
                        if depth == 0:
                            break
                    j -= 1
                if j > 0 and toks[j - 1][0] == 'id':
                    name = toks[j - 1][1]
            attr = text == '[' and i > 0 and toks[i - 1][1] in (';', '{', '}', ']', ')') and False
            if text == '[' and (i == 0 or toks[i - 1][1] in (';', '{', '}', ']')):
                attr = True
            stack.append([name if text == '(' else ('[attr]' if attr else (text if text == '{' else '[')), 0, qual])
            i += 1
            continue
        if kind == 'op' and text in ')]}':
            if stack:
                stack.pop()
            i += 1
            continue
        if kind == 'op' and text == ',' and stack:
            stack[-1][1] += 1
            i += 1
            continue
        if kind in ('str', 'vstr', 'istr', 'raw'):
            # A group: literal (+ literal)*.
            start = i
            parts = [toks[i]]
            j = i + 1
            while j + 1 < n and toks[j][1] == '+' and toks[j + 1][0] in ('str', 'vstr', 'istr', 'raw'):
                parts.append(toks[j + 1])
                j += 2
            interp = any(p[0] == 'istr' for p in parts)
            followed_by_plus = j < n and toks[j][1] == '+'
            preceded_by_plus = start > 0 and toks[start - 1][1] == '+'
            value = ''.join(unescape((p[0], p[1])) if p[0] != 'istr' else p[1] for p in parts)
            ctx = classify(toks, start, stack)
            k = ctx[0]
            if line in ignored_lines:
                k = 'other'
            results.append(Text(value, rel, line, k, ctx[1], ctx[2], interp or followed_by_plus or preceded_by_plus))
            i = j
            continue
        i += 1
    return results


def classify(toks, i, stack):
    prev = toks[i - 1] if i > 0 else ('', '', 0)
    prev2 = toks[i - 2] if i > 1 else ('', '', 0)
    if prev[1] == 'case':
        return ('other', None, None)
    if any(s[0] == '[attr]' for s in stack):
        return ('other', None, None)
    if prev[1] == '=' and prev2[0] == 'id':
        if prev2[1] in SINK_ASSIGN:
            return ('key', prev2[1], 0)
        if prev2[1] in ('Name', 'Id', 'Key', 'Path', 'Url', 'FileName', 'Extension', 'Format', 'Filter', 'Pattern',
                        'Identifier', 'SettingsKey', 'ContentType', 'Method', 'Glyph', 'Icon', 'Unit', 'Suffix'):
            return ('other', None, None)
    if stack:
        call, arg, qual = stack[-1]
        # Inside new[] { ... } as an argument: look at the call around it.
        if call == '{' and len(stack) >= 2 and stack[-2][0] in SINK_CALLS:
            outer = stack[-2]
            if outer[1] in SINK_CALLS[outer[0]]:
                return ('key', outer[0], outer[1])
        if call in TR_CALLS:
            if arg in TR_CALLS[call]:
                if call in ('TrN', 'TrNFormat') and arg == 1:
                    return ('plural-one', call, arg)
                if call == 'TrC' and arg == 0:
                    return ('context', call, arg)
                return ('key', call, arg)
            return ('other', call, arg)
        if call in SINK_CALLS and arg in SINK_CALLS[call]:
            return ('key', call, arg)
        if call in NOT_UI_CALLS or (call and call.endswith('Exception')):
            return ('other', call, arg)
        if qual and LOGGERS.search(qual):
            return ('other', call, arg)
        return ('candidate', call, arg)
    return ('candidate', None, None)


WORD = re.compile(r'[A-Za-z]{2,}')


def looks_like_ui(value):
    """A guess whether a literal outside Tr is interface text."""
    v = value.strip()
    if len(v) < 2 or not WORD.search(v):
        return False
    if v.startswith(('http://', 'https://', '/', '\\', '.', '#', '{', '<', '--', 'SELECT', 'application/', 'text/')):
        return False
    if re.fullmatch(r'[\w.\-/\\:]+', v) and not re.fullmatch(r'[A-Z][a-z]+', v):
        # identifiers, keys, file names, paths (one token) - but "Fans" may be UI
        return False
    if re.fullmatch(r'[A-Z][a-z]+', v) and len(v) < 3:
        return False
    if re.search(r'[a-z][A-Z]', v) and ' ' not in v:
        return False
    if re.fullmatch(r'[0-9.,:%\s{}A-Za-z]{0,6}', v) and ' ' not in v and not v[0].isupper():
        return False
    if v.count('{') and re.fullmatch(r'[{}\d:\s#0.,;+\-%A-Za-z/°]*', v) and not WORD.search(re.sub(r'\{[^}]*\}', '', v)):
        return False
    if '=' in v and ' ' not in v:
        return False
    if v.lower() == v and ' ' not in v:
        return False
    return True


NOT_UI_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'not-ui.txt')
_not_ui = None


def not_ui():
    """tools/i18n/not-ui.txt: 'path' (a whole file is not UI) or 'path<TAB>text' (one literal is not)."""
    global _not_ui
    if _not_ui is None:
        files, texts = set(), set()
        if os.path.exists(NOT_UI_FILE):
            for line in open(NOT_UI_FILE, encoding='utf-8'):
                line = line.rstrip('\r\n')
                if not line or line.startswith('#'):
                    continue
                if '\t' in line:
                    f, t = line.split('\t', 1)
                    texts.add((f.strip(), t))
                else:
                    files.add(line.strip())
        _not_ui = (files, texts)
    return _not_ui


def in_scope(rel):
    r = rel.replace('\\', '/')
    if any(s in r for s in SKIP):
        return False
    return any(r.startswith(g) for g in UI_GLOBS) or any(r.startswith(g) for g in UI_LIB)


def walk_cs():
    for base, dirs, files in os.walk(ROOT):
        rb = os.path.relpath(base, ROOT).replace('\\', '/')
        if rb.startswith(('.git', '.worktrees', 'obj', 'bin', 'artifacts', 'External', 'tests', 'tools')):
            dirs[:] = []
            continue
        for f in files:
            if f.endswith('.cs'):
                rel = (rb + '/' + f) if rb != '.' else f
                yield os.path.join(base, f), rel


# t('...') and tf('...', ...) (Resources/Web/view.js); tn(n, 'one', 'other'),
# whose key is the "other" form; data-i18n, data-i18n-title, -aria-label,
# -placeholder="..." in the page. The web server finds the same keys for
# i18n.json (Hardware/Remote/WebLanguage.cs): keep the patterns in step.
WEB_T = re.compile(r'''\btf?\(\s*(['"])((?:\\.|(?!\1).)*)\1''')
WEB_TN = re.compile(r'''\btn\(\s*[^,()]*(?:\([^()]*\)[^,()]*)*,\s*(['"])((?:\\.|(?!\1).)*)\1\s*,\s*(['"])((?:\\.|(?!\3).)*)\3''')
WEB_ATTR = re.compile(r'''data-i18n(?:-[a-z]+)*=(['"])(.*?)\1''')


def web_unescape(text):
    return text.replace("\\'", "'").replace('\\"', '"')


def scan_web():
    keys = []
    web = os.path.join(ROOT, 'Resources', 'Web')
    for f in sorted(os.listdir(web)):
        if not f.endswith(('.js', '.html')):
            continue
        src = open(os.path.join(web, f), encoding='utf-8-sig').read()
        for m in WEB_T.finditer(src):
            keys.append((web_unescape(m.group(2)), 'Resources/Web/' + f, None))
        for m in WEB_TN.finditer(src):
            keys.append((web_unescape(m.group(4)), 'Resources/Web/' + f, web_unescape(m.group(2))))
        for m in WEB_ATTR.finditer(src):
            keys.append((m.group(2), 'Resources/Web/' + f, None))
    return keys


def collect():
    """(keys: OrderedDict key -> {'files': [...], 'one': str|None}, candidates: [Text], all texts)."""
    keys = OrderedDict()
    candidates = []
    per_file = OrderedDict()
    for path, rel in sorted(walk_cs(), key=lambda x: x[1]):
        if not in_scope(rel) and not re.search(r'Tr(?:F|C|N|NFormat)?\(', read_source(path)):
            continue
        texts = scan_cs(path, rel)
        stats = per_file.setdefault(rel, [0, 0])
        pending_one = None
        pending_context = None
        for t in texts:
            if t.kind == 'plural-one':
                pending_one = t.value
                continue
            if t.kind == 'context':
                pending_context = t.value
                continue
            if t.kind == 'key' and t.call == 'TrC' and pending_context is not None:
                # TrC("load", "Light"): the catalog key is "load|Light".
                t.value = pending_context + '|' + t.value
                pending_context = None
            if t.kind == 'key':
                if t.interp:
                    # A text built at run time passed to Tr or a settings sink: it has no
                    # key, so it stays English. Use TrF("... {0} ...", value) instead.
                    if in_scope(rel):
                        candidates.append(t)
                        stats[1] += 1
                    continue
                entry = keys.setdefault(t.value, {'files': [], 'one': None})
                if rel not in entry['files']:
                    entry['files'].append(rel)
                if t.call in ('TrN', 'TrNFormat') and pending_one is not None:
                    entry['one'] = pending_one
                pending_one = None
                stats[0] += 1
            elif t.kind == 'candidate' and in_scope(rel) and looks_like_ui(t.value) and                     rel not in not_ui()[0] and (rel, t.value) not in not_ui()[1]:
                candidates.append(t)
                stats[1] += 1
    for k, f, one in scan_web():
        entry = keys.setdefault(k, {'files': [], 'one': None})
        if one is not None:
            entry['one'] = one
        if f not in entry['files']:
            entry['files'].append(f)
        per_file.setdefault(f, [0, 0])[0] += 1
    # Texts kept English where they are written (they are also ids or saved
    # data) and translated with Tr(value) where they are shown.
    if os.path.exists(DISPLAY_KEYS_FILE):
        for line in open(DISPLAY_KEYS_FILE, encoding='utf-8'):
            line = line.rstrip('\r\n')
            if not line or line.startswith('#'):
                continue
            f, k = line.split('\t', 1) if '\t' in line else ('tools/i18n/display-keys.txt', line)
            entry = keys.setdefault(k, {'files': [], 'one': None})
            if f not in entry['files']:
                entry['files'].append(f)
    return keys, candidates, per_file


DISPLAY_KEYS_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'display-keys.txt')


# ---- catalogs ------------------------------------------------------------------------------

def load_catalog(path):
    """(header dict, strings as list of (key, value)) keeping repeats, to report them."""
    raw = open(path, encoding='utf-8-sig').read()
    pairs_seen = []

    def hook(pairs):
        pairs_seen.append(pairs)
        return OrderedDict(pairs)

    data = json.loads(raw, object_pairs_hook=hook)
    strings_pairs = None
    for pairs in pairs_seen:
        if data.get('strings') is not None and OrderedDict(pairs) == data['strings']:
            strings_pairs = pairs
    return data, strings_pairs or list(data.get('strings', {}).items())


PH = re.compile(r'\{(\d+)(?:[,:][^}]*)?\}')


def placeholders(s):
    return sorted(set(int(m.group(1)) for m in PH.finditer(s.replace('{{', '').replace('}}', ''))))


PLURAL_NEEDS = {'en': ['one', 'other'], 'fr': ['one', 'other'], 'pl': ['one', 'few', 'many'],
                'ru': ['one', 'few', 'many'], 'cs': ['one', 'few', 'other'], 'ja': ['other']}


def write_template(keys):
    strings = OrderedDict()
    for k, e in keys.items():
        if e['one'] is not None:
            strings[k] = OrderedDict([('one', e['one']), ('other', k)])
        else:
            strings[k] = k
    data = OrderedDict([
        ('language', 'xx'), ('name', 'English name of the language'), ('nativeName', 'The language in itself'),
        ('culture', 'xx-XX'), ('plural', 'en'), ('translators', []),
        ('strings', strings),
    ])
    os.makedirs(LANG_DIR, exist_ok=True)
    with open(TEMPLATE, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write('\n')
    print('wrote %s: %d keys (%d plural)' % (os.path.relpath(TEMPLATE, ROOT), len(strings),
                                            sum(1 for e in keys.values() if e['one'] is not None)))


def catalogs(selected):
    out = []
    for f in sorted(os.listdir(LANG_DIR)):
        if f.endswith('.json') and 'template' not in f:
            lang = f[:-5]
            if not selected or lang in selected:
                out.append((lang, os.path.join(LANG_DIR, f)))
    return out


def check(selected, verbose=False):
    keys, _, _ = collect()
    broken = False
    for lang, path in catalogs(selected):
        data, pairs = load_catalog(path)
        rule = data.get('plural', 'en')
        seen = set()
        problems = []
        translated = 0
        for k, v in pairs:
            if k in seen:
                problems.append('repeated key: ' + k)
                continue
            seen.add(k)
            want = placeholders(k)
            if isinstance(v, str):
                if not v:
                    continue
                if placeholders(v) != want:
                    problems.append('placeholders %s instead of %s: %s' % (placeholders(v), want, k))
                if v.count('{') - v.count('{{') * 2 != k.count('{') - k.count('{{') * 2 and not want:
                    problems.append('braces differ: ' + k)
                translated += 1
            elif isinstance(v, dict):
                for form, text in v.items():
                    if form not in ('zero', 'one', 'two', 'few', 'many', 'other'):
                        problems.append('unknown plural form %s: %s' % (form, k))
                    elif not set(placeholders(text)) <= set(want):
                        problems.append('placeholders in %s: %s' % (form, k))
                for need in PLURAL_NEEDS.get(rule, ['other']):
                    if need not in v and 'other' not in v:
                        problems.append('plural form %s missing: %s' % (need, k))
                translated += 1
            else:
                problems.append('not a text: ' + k)
        missing = [k for k in keys if k not in seen]
        unused = [k for k in seen if k not in keys]
        total = len(keys)
        print('%s (%s): %d of %d translated (%.1f %%), %d missing, %d unused, %d problems' % (
            lang, data.get('nativeName', '?'), total - len(missing), total,
            100.0 * (total - len(missing)) / max(1, total), len(missing), len(unused), len(problems)))
        for p in problems:
            print('  PROBLEM ' + p)
            broken = True
        if verbose:
            for k in missing:
                print('  missing: ' + k)
            for k in unused:
                print('  unused: ' + k)
    return 1 if broken else 0


def coverage(verbose):
    keys, candidates, per_file = collect()
    total_keys = sum(s[0] for s in per_file.values())
    total_cand = sum(s[1] for s in per_file.values())
    rows = [(f, s) for f, s in per_file.items() if s[0] or s[1]]
    rows.sort(key=lambda r: -r[1][1])
    if verbose:
        for f, s in rows:
            if s[1]:
                print('%5d untranslated %5d in Tr  %s' % (s[1], s[0], f))
    print('UI texts: %d through Tr (%d distinct keys), %d literal texts that look like UI and are not: %.1f %% covered'
          % (total_keys, len(keys), total_cand, 100.0 * total_keys / max(1, total_keys + total_cand)))


def untranslated(path_filter):
    _, candidates, _ = collect()
    for t in candidates:
        if path_filter in t.file:
            print('%s:%d: %s%s' % (t.file, t.line, json.dumps(t.value, ensure_ascii=False)[:140],
                                    '  [+]' if t.interp else ''))


def merge(lang, part):
    path = os.path.join(LANG_DIR, lang + '.json')
    data = json.load(open(path, encoding='utf-8-sig'), object_pairs_hook=OrderedDict)
    add = json.load(open(part, encoding='utf-8-sig'), object_pairs_hook=OrderedDict)
    if 'strings' in add:
        add = add['strings']
    keys, _, _ = collect()
    strings = data.setdefault('strings', OrderedDict())
    n = 0
    for k, v in add.items():
        if k in keys and v:
            strings[k] = v
            n += 1
    # Keep the order of the template, so diffs stay small.
    ordered = OrderedDict((k, strings[k]) for k in keys if k in strings)
    for k, v in strings.items():
        if k not in ordered:
            ordered[k] = v
    data['strings'] = ordered
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write('\n')
    print('merged %d entries into %s' % (n, lang + '.json'))


def main(argv):
    if not argv or argv[0] in ('-h', '--help'):
        print(__doc__)
        return 0
    cmd, rest = argv[0], argv[1:]
    if cmd == 'template':
        keys, _, _ = collect()
        write_template(keys)
        return 0
    if cmd == 'check':
        verbose = '-v' in rest
        return check([a for a in rest if a != '-v'], verbose)
    if cmd == 'coverage':
        coverage('-v' in rest)
        return 0
    if cmd == 'untranslated':
        untranslated(rest[0] if rest else '')
        return 0
    if cmd == 'merge':
        merge(rest[0], rest[1])
        return 0
    print('unknown command ' + cmd)
    return 2


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    sys.exit(main(sys.argv[1:]))
