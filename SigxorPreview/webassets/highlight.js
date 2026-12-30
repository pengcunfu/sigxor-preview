/* 轻量语法高亮：按扩展名选择注释 / 字符串 / 关键字规则，输出带 hl-* 类名的 HTML。 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});

  const KEYWORDS = {
    c: new Set(("if else for while do switch case default break continue return goto struct enum union typedef const static extern volatile inline register sizeof auto void int char short long float double signed unsigned bool true false nullptr NULL class public private protected virtual override new delete this namespace using template typename operator friend try catch throw foreach in out ref params yield lock is as base async await var let readonly sealed interface abstract record string object byte decimal event delegate").split(" ")),
    js: new Set(("if else for while do switch case default break continue return function var let const class extends new delete typeof instanceof in of this super import export from as async await yield try catch finally throw true false null undefined void static get set").split(" ")),
    py: new Set(("if elif else for while break continue pass return def class import from as with try except finally raise lambda yield global nonlocal assert del in is not and or None True False async await self").split(" ")),
    sql: new Set(("select from where insert into values update set delete create table drop alter add index primary key foreign references join left right inner outer on group by order having limit offset union all distinct as and or not null is in like between exists case when then else end").split(" ")),
    sh: new Set(("if then else elif fi for while do done case esac function in return exit echo export local readonly source alias cd set unset test").split(" ")),
  };

  const COMMENT_SLASH = "\\/\\/[^\\n]*|\\/\\*[\\s\\S]*?\\*\\/";
  const COMMENT_HASH = "#[^\\n]*";
  const COMMENT_HTML = "<!--[\\s\\S]*?-->";
  const COMMENT_SQL = "--[^\\n]*";
  const STRING_DEFAULT = "\"(?:\\\\.|[^\"\\\\\\n])*\"|'(?:\\\\.|[^'\\\\\\n])*'|`(?:\\\\.|[^`\\\\])*`";
  const STRING_PY = "\"\"\"[\\s\\S]*?\"\"\"|'''[\\s\\S]*?'''|" + STRING_DEFAULT;
  const NUMBER_RE = "\\b(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|\\d[\\d_]*(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)\\b";
  const WORD_RE = "[A-Za-z_$][\\w$]*";
  const KEY_YAML = "^[ \\t]*[\\w.-]+(?=\\s*:)";
  const KEY_TOML = "^[ \\t]*[\\w.-]+(?=\\s*=)|^\\s*\\[\\[?[\\w.-]+\\]\\]?";

  function langFor(ext) {
    ext = String(ext || "").toLowerCase();
    if (ext === ".log") return "log";
    if (ext === ".json") return "json";
    if (ext === ".yaml" || ext === ".yml") return "yaml";
    if ([".toml", ".ini", ".conf", ".cfg", ".properties", ".env"].includes(ext)) return "toml";
    if ([".js", ".jsx", ".ts", ".tsx", ".vue", ".svelte", ".mjs", ".cjs"].includes(ext)) return "js";
    if (ext === ".py") return "py";
    if (ext === ".sql") return "sql";
    if ([".sh", ".bat", ".cmd", ".ps1", ".psm1"].includes(ext)) return "sh";
    if ([".html", ".htm", ".xhtml", ".xml", ".xaml", ".axaml", ".razor", ".cshtml", ".svg"].includes(ext)) return "html";
    if ([".css", ".scss", ".less"].includes(ext)) return "css";
    if ([".cs", ".csx", ".java", ".kt", ".kts", ".scala", ".groovy", ".dart", ".swift", ".c", ".cpp", ".cc",
      ".h", ".hpp", ".m", ".mm", ".go", ".rs", ".rb", ".php", ".lua", ".sol", ".proto", ".vb", ".fs", ".fsx"].includes(ext)) return "c";
    if ([".md", ".markdown", ".txt", ".text"].includes(ext)) return "plain";
    return "plain";
  }

  function highlightLog(text) {
    const esc = QL.util.escapeHtml;
    return text.split("\n").map(line => {
      let html = esc(line);
      html = html.replace(/(\d{4}[-/]\d{2}[-/]\d{2}[ T]\d{2}:\d{2}:\d{2}(?:\.\d+)?)/, '<span class="hl-num">$1</span>');
      html = html.replace(/\b(ERROR|FATAL|CRITICAL)\b/g, '<span class="hl-str">$1</span>');
      html = html.replace(/\bWARN(?:ING)?\b/g, '<span class="hl-key">$&</span>');
      html = html.replace(/\bINFO\b/g, '<span class="hl-kw">$&</span>');
      html = html.replace(/\bDEBUG\b/g, '<span class="hl-com">$&</span>');
      html = html.replace(/\b\w+Exception\b/g, '<span class="hl-type">$&</span>');
      return html;
    }).join("\n");
  }

  function highlight(text, ext) {
    const esc = QL.util.escapeHtml;
    if (!text) return "";
    if (text.length > 300000) return esc(text);

    const lang = langFor(ext);
    if (lang === "plain") return esc(text);
    if (lang === "log") return highlightLog(text);

    let commentRe = null;
    let stringRe = STRING_DEFAULT;
    let keywordSet = KEYWORDS.c;
    let keyRe = null;
    let multiline = false;

    if (lang === "c") commentRe = COMMENT_SLASH;
    else if (lang === "js") { commentRe = COMMENT_SLASH; keywordSet = KEYWORDS.js; }
    else if (lang === "json") { commentRe = null; keywordSet = new Set(["true", "false", "null"]); }
    else if (lang === "py") { commentRe = COMMENT_HASH; stringRe = STRING_PY; keywordSet = KEYWORDS.py; }
    else if (lang === "sql") { commentRe = COMMENT_SQL; keywordSet = KEYWORDS.sql; }
    else if (lang === "sh") { commentRe = COMMENT_HASH; keywordSet = KEYWORDS.sh; }
    else if (lang === "html") { commentRe = COMMENT_HTML; keywordSet = new Set(); }
    else if (lang === "css") { commentRe = "\\/\\*[\\s\\S]*?\\*\\/"; keywordSet = new Set(); }
    else if (lang === "yaml") { commentRe = COMMENT_HASH; keyRe = KEY_YAML; keywordSet = new Set(["true", "false", "null", "True", "False", "Null", "yes", "no", "on", "off"]); multiline = true; }
    else if (lang === "toml") { commentRe = COMMENT_HASH; keyRe = KEY_TOML; keywordSet = new Set(["true", "false"]); multiline = true; }

    const parts = [];
    const groups = [];
    if (commentRe) { parts.push(`(?<com>${commentRe})`); groups.push("com"); }
    if (keyRe) { parts.push(`(?<key>${keyRe})`); groups.push("key"); }
    parts.push(`(?<str>${stringRe})`); groups.push("str");
    parts.push(`(?<num>${NUMBER_RE})`); groups.push("num");
    parts.push(`(?<word>${WORD_RE})`); groups.push("word");

    const re = new RegExp(parts.join("|"), multiline ? "gm" : "g");
    let out = "";
    let last = 0;
    let m;
    while ((m = re.exec(text)) !== null) {
      if (m.index > last) out += esc(text.slice(last, m.index));
      last = m.index + m[0].length;
      const g = m.groups || {};
      if (g.com) out += `<span class="hl-com">${esc(m[0])}</span>`;
      else if (g.key) out += `<span class="hl-key">${esc(m[0])}</span>`;
      else if (g.str) out += `<span class="hl-str">${esc(m[0])}</span>`;
      else if (g.num) out += `<span class="hl-num">${esc(m[0])}</span>`;
      else if (g.word) {
        const word = m[0];
        if (keywordSet.has(word)) out += `<span class="hl-kw">${esc(word)}</span>`;
        else {
          let next = "";
          for (let i = last; i < text.length; i++) {
            if (!/\s/.test(text[i])) { next = text[i]; break; }
          }
          if (next === "(") out += `<span class="hl-fn">${esc(word)}</span>`;
          else if (/^[A-Z]/.test(word)) out += `<span class="hl-type">${esc(word)}</span>`;
          else out += esc(word);
        }
      }
      if (m[0].length === 0) re.lastIndex++;
    }
    if (last < text.length) out += esc(text.slice(last));
    return out;
  }

  QL.highlight = highlight;
})();
