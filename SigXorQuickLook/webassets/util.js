/* 通用 DOM / 虚拟表格 / 模态框工具 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const util = (QL.util = {});

  function el(tag, attrs, ...children) {
    const node = document.createElement(tag);
    if (attrs) {
      for (const key of Object.keys(attrs)) {
        const value = attrs[key];
        if (value == null || value === false) continue;
        if (key === "class") node.className = value;
        else if (key === "text") node.textContent = value;
        else if (key === "html") node.innerHTML = value;
        else if (key === "style" && typeof value === "object") Object.assign(node.style, value);
        else if (key.startsWith("on") && typeof value === "function")
          node.addEventListener(key.slice(2).toLowerCase(), value);
        else if (key === "dataset") Object.assign(node.dataset, value);
        else node.setAttribute(key, value === true ? "" : String(value));
      }
    }
    for (const child of children.flat(Infinity)) {
      if (child == null || child === false) continue;
      node.appendChild(typeof child === "string" || typeof child === "number"
        ? document.createTextNode(String(child))
        : child);
    }
    return node;
  }
  util.el = el;

  util.escapeHtml = function (text) {
    return String(text == null ? "" : text).replace(/[&<>"']/g, c => ({
      "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
    }[c]));
  };

  util.qs = id => document.getElementById(id);

  util.setText = function (id, text) {
    const node = typeof id === "string" ? document.getElementById(id) : id;
    if (node) node.textContent = text == null ? "" : String(text);
  };

  util.loadScript = function (src) {
    const key = "ql-script:" + src;
    if (util._scripts && util._scripts[key]) return util._scripts[key];
    util._scripts = util._scripts || {};
    util._scripts[key] = new Promise((resolve, reject) => {
      const existing = document.querySelector(`script[data-src="${CSS.escape(src)}"]`);
      if (existing) { resolve(); return; }
      const script = document.createElement("script");
      script.src = src;
      script.dataset.src = src;
      script.onload = () => resolve();
      script.onerror = () => reject(new Error("加载脚本失败：" + src));
      document.head.appendChild(script);
    });
    return util._scripts[key];
  };

  util.loadCss = function (href) {
    if (document.querySelector(`link[data-href="${CSS.escape(href)}"]`)) return;
    const link = document.createElement("link");
    link.rel = "stylesheet";
    link.href = href;
    link.dataset.href = href;
    document.head.appendChild(link);
  };

  util.debounce = function (fn, wait) {
    let timer = 0;
    return function (...args) {
      clearTimeout(timer);
      timer = setTimeout(() => fn.apply(this, args), wait);
    };
  };

  util.formatTime = function (seconds) {
    if (!isFinite(seconds) || seconds < 0) return "--:--";
    const m = Math.floor(seconds / 60);
    const s = Math.floor(seconds % 60);
    return m + ":" + (s < 10 ? "0" : "") + s;
  };

  /* ---------------- 虚拟表格 ----------------
     options: {
       columns: [{ title, width, flex, align }],
       rowHeight (default 24),
       rowCount,
       getRow(index) -> { cells: [...], className?, titles?: [...] } | array,
       onSelect(index), onActivate(index), selectedIndex
     }
  */
  util.createVirtualTable = function (container, options) {
    const columns = options.columns || [];
    const rowHeight = options.rowHeight || 24;
    let rowCount = options.rowCount || 0;
    let selectedIndex = options.selectedIndex == null ? -1 : options.selectedIndex;

    const headInner = el("div", { class: "vt-head-inner" });
    columns.forEach(col => {
      const style = {};
      if (col.flex) { style.flex = String(col.flex); if (col.width) style.minWidth = col.width + "px"; }
      else if (col.width) { style.width = col.width + "px"; style.flex = "0 0 auto"; }
      if (col.align === "right") style.textAlign = "right";
      headInner.appendChild(el("div", { class: "vt-cell", style, text: col.title || "" }));
    });
    const head = el("div", { class: "vt-head" }, headInner);

    const spacer = el("div", { class: "vt-spacer" });
    const rowsEl = el("div", { class: "vt-rows" });
    const body = el("div", { class: "vt-body", tabindex: "0" }, spacer, rowsEl);
    const root = el("div", { class: "vt-root" }, head, body);
    container.appendChild(root);

    let rendered = false;

    function rowAt(index) {
      const row = options.getRow ? options.getRow(index) : null;
      if (!row) return { cells: [] };
      return Array.isArray(row) ? { cells: row } : row;
    }

    function totalWidth() {
      let sum = 0;
      for (const col of columns) sum += col.width || 0;
      return Math.max(sum, body.clientWidth || 0);
    }

    function render() {
      const viewport = body.clientHeight || 400;
      const scrollTop = body.scrollTop;
      const start = Math.max(0, Math.floor(scrollTop / rowHeight) - 2);
      const visible = Math.ceil(viewport / rowHeight) + 4;
      const end = Math.min(rowCount, start + visible);
      const width = totalWidth();
      rowsEl.style.width = width + "px";
      headInner.style.width = width + "px";
      headInner.style.transform = `translateX(${-body.scrollLeft}px)`;
      rowsEl.style.transform = `translateY(${start * rowHeight}px)`;
      rowsEl.innerHTML = "";
      const frag = document.createDocumentFragment();
      for (let i = start; i < end; i++) {
        const row = rowAt(i);
        const cls = ["vt-row"];
        if (i === selectedIndex) cls.push("selected");
        if (i % 2 === 1) cls.push("alt");
        if (row.className) cls.push(row.className);
        const rowNode = el("div", { class: cls.join(" "), style: { height: rowHeight + "px", lineHeight: rowHeight + "px" }, dataset: { index: String(i) } });
        for (let c = 0; c < columns.length; c++) {
          const col = columns[c];
          const style = {};
          if (col.flex) { style.flex = String(col.flex); if (col.width) style.minWidth = col.width + "px"; }
          else if (col.width) { style.width = col.width + "px"; style.flex = "0 0 auto"; }
          if (col.align === "right") style.textAlign = "right";
          const text = row.cells && row.cells[c] != null ? String(row.cells[c]) : "";
          const title = row.titles && row.titles[c] ? row.titles[c] : text;
          const cell = el("div", { class: "vt-cell" + (col.align === "right" ? " right" : ""), style, text, title });
          rowNode.appendChild(cell);
        }
        frag.appendChild(rowNode);
      }
      rowsEl.appendChild(frag);
      rendered = true;
    }

    function setRowCount(count) {
      rowCount = Math.max(0, count | 0);
      spacer.style.height = rowCount * rowHeight + "px";
      render();
    }

    function setSelected(index) {
      selectedIndex = index;
      render();
    }

    function refresh() {
      spacer.style.height = rowCount * rowHeight + "px";
      render();
    }

    function scrollToIndex(index) {
      if (index < 0 || index >= rowCount) return;
      const top = index * rowHeight;
      const viewTop = body.scrollTop;
      const viewBottom = viewTop + body.clientHeight;
      if (top < viewTop) body.scrollTop = top;
      else if (top + rowHeight > viewBottom) body.scrollTop = top + rowHeight - body.clientHeight;
    }

    function onClick(ev) {
      const row = ev.target.closest(".vt-row");
      if (!row) return;
      const index = Number(row.dataset.index);
      if (!Number.isFinite(index)) return;
      selectedIndex = index;
      render();
      if (options.onSelect) options.onSelect(index);
    }

    function onDblClick(ev) {
      const row = ev.target.closest(".vt-row");
      if (!row) return;
      const index = Number(row.dataset.index);
      if (!Number.isFinite(index)) return;
      selectedIndex = index;
      render();
      if (options.onActivate) options.onActivate(index);
    }

    let raf = 0;
    function onScroll() {
      if (raf) return;
      raf = requestAnimationFrame(() => { raf = 0; render(); });
    }

    body.addEventListener("scroll", onScroll, { passive: true });
    body.addEventListener("click", onClick);
    body.addEventListener("dblclick", onDblClick);
    const resizeObserver = typeof ResizeObserver !== "undefined"
      ? new ResizeObserver(() => { if (rendered) render(); })
      : null;
    if (resizeObserver) resizeObserver.observe(body);

    setRowCount(rowCount);

    return {
      root,
      body,
      refresh,
      setRowCount,
      setSelected,
      getSelected: () => selectedIndex,
      scrollToIndex,
      dispose() {
        body.removeEventListener("scroll", onScroll);
        body.removeEventListener("click", onClick);
        body.removeEventListener("dblclick", onDblClick);
        if (resizeObserver) resizeObserver.disconnect();
        root.remove();
      },
    };
  };

  /* ---------------- 模态对话框 ---------------- */
  util.showModal = function ({ title, message, buttons }) {
    return new Promise(resolve => {
      const root = document.getElementById("modal-root");
      const backdrop = el("div", { class: "modal-backdrop" });
      const actions = el("div", { class: "modal-actions" });
      (buttons || [{ label: "确定", value: "ok", primary: true }]).forEach(b => {
        actions.appendChild(el("button", {
          class: "btn" + (b.primary ? " primary" : ""),
          text: b.label,
          onClick: () => close(b.value),
        }));
      });
      const box = el("div", { class: "modal" },
        el("div", { class: "modal-title", text: title || "" }),
        el("div", { class: "modal-msg", text: message || "" }),
        actions);
      backdrop.appendChild(box);
      root.appendChild(backdrop);
      if (QL.bridge) QL.bridge.call("preview.modalState", { open: true }).catch(() => {});

      function onKey(e) {
        if (e.key === "Escape") { e.stopPropagation(); e.preventDefault(); close("cancel"); }
      }
      function close(value) {
        document.removeEventListener("keydown", onKey, true);
        backdrop.remove();
        if (QL.bridge) QL.bridge.call("preview.modalState", { open: false }).catch(() => {});
        resolve(value);
      }
      document.addEventListener("keydown", onKey, true);
      const primary = actions.querySelector(".primary") || actions.querySelector("button");
      if (primary) primary.focus();
    });
  };

  /* 注册视图 */
  QL.views = QL.views || {};
})();
