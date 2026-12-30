/* 加载 / 信息卡片 / 文件夹 / CSV 表格 / 压缩包列表 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  /* ---------------- 加载中 ---------------- */
  QL.views.loading = {
    mount(container, data, ctx) {
      container.appendChild(el("div", { class: "loading-view" },
        el("div", { class: "spinner" }),
        el("span", { text: data.message || "正在加载…" })));
      ctx.reportRendered();
      return {};
    },
  };

  /* ---------------- 信息卡片 ---------------- */
  QL.views.info = {
    mount(container, data, ctx) {
      const view = el("div", { class: "info-view" });
      view.appendChild(el("div", { class: "info-icon", text: "ℹ" }));
      view.appendChild(el("div", { class: "info-title", text: data.title || "" }));
      if (data.message) view.appendChild(el("div", { class: "info-msg", text: data.message }));
      if (data.actionLabel && data.action) {
        const btn = el("button", {
          class: "btn primary",
          text: data.actionLabel,
          style: { marginTop: "16px" },
          onClick: () => QL.bridge.call("info.action", { action: data.action }).catch(() => {}),
        });
        view.appendChild(btn);
      }
      container.appendChild(view);
      ctx.reportRendered();
      return {};
    },
  };

  /* ---------------- 文件夹 ---------------- */
  function iconFor(entry) {
    if (entry.isDirectory) return "📁";
    switch (entry.kindText) {
      case "图片": return "🖼";
      case "代码": return "📄";
      case "网页": return "🌐";
      case "音频": return "🎵";
      case "视频": return "🎬";
      case "SVG": return "🖼";
      case "压缩包": return "📦";
      case "表格": return "📊";
      case "字体": return "🔤";
      case "PDF": return "📕";
      case "Markdown": return "📝";
      case "文档": return "📘";
      case "二进制": return "🔢";
      default: return "📄";
    }
  }

  QL.views.folder = {
    mount(container, data, ctx) {
      let state = data || { entries: [], currentDirectory: "", canGoBack: false, canGoForward: false, statusText: "" };
      let selectedIndex = state.entries && state.entries.length ? 0 : -1;

      const btnBack = el("button", { class: "btn", text: "←", title: "后退" });
      const btnForward = el("button", { class: "btn", text: "→", title: "前进" });
      const btnUp = el("button", { class: "btn", text: "↑", title: "上级目录" });
      const btnRefresh = el("button", { class: "btn", text: "⟳", title: "刷新" });
      const pathInput = el("input", { class: "input folder-path", type: "text", title: "当前路径" });
      const btnGo = el("button", { class: "btn", text: "转到", title: "进入输入的目录" });
      const btnExplorer = el("button", { class: "btn", text: "资源管理器", title: "在资源管理器中打开当前目录" });
      const toolbar = el("div", { class: "tb folder-tb" },
        btnBack, btnForward, btnUp, btnRefresh, pathInput, btnGo, btnExplorer);

      const tableHost = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      const statusBar = el("div", { class: "folder-status" });
      const root = el("div", { class: "folder-root" }, toolbar, tableHost, statusBar);
      container.appendChild(root);

      const table = QL.util.createVirtualTable(tableHost, {
        columns: [
          { title: "名称", flex: 1, width: 320 },
          { title: "大小", width: 110, align: "right" },
          { title: "修改时间", width: 160 },
        ],
        rowHeight: 24,
        rowCount: 0,
        getRow(i) {
          const entry = state.entries[i];
          if (!entry) return ["", "", ""];
          return {
            cells: [`${iconFor(entry)}  ${entry.name}`, entry.sizeText || "", entry.modifiedText || ""],
            titles: [entry.fullPath, entry.sizeText || "", entry.modifiedText || ""],
          };
        },
        onSelect(i) { selectedIndex = i; },
        onActivate(i) { activate(i); },
      });

      function applyState(next) {
        if (!next || !Array.isArray(next.entries)) return;
        state = next;
        btnBack.disabled = !state.canGoBack;
        btnForward.disabled = !state.canGoForward;
        pathInput.value = state.currentDirectory || "";
        statusBar.textContent = state.statusText || "";
        selectedIndex = state.entries.length ? 0 : -1;
        table.body.scrollTop = 0;
        table.setRowCount(state.entries.length);
        table.setSelected(selectedIndex);
      }

      async function callFolder(method, params) {
        try {
          const res = await QL.bridge.call(method, params || {});
          if (res && Array.isArray(res.entries)) applyState(res);
        } catch (err) {
          statusBar.textContent = "操作失败：" + (err && err.message || err);
        }
      }

      function activate(index) {
        const entry = state.entries[index];
        if (!entry) return;
        if (entry.isDirectory) {
          callFolder("folder.navigate", { path: entry.fullPath });
        } else {
          callFolder("folder.activate", { path: entry.fullPath });
        }
      }

      function navigateFromInput() {
        const path = pathInput.value.trim();
        if (!path) return;
        callFolder("folder.navigate", { path });
      }

      function moveSelection(delta) {
        const count = state.entries.length;
        if (count === 0) return;
        selectedIndex = Math.max(0, Math.min(count - 1, selectedIndex + delta));
        table.setSelected(selectedIndex);
        table.scrollToIndex(selectedIndex);
      }

      function onTableKey(ev) {
        if (ev.key === "ArrowDown") { ev.preventDefault(); ev.stopPropagation(); moveSelection(1); }
        else if (ev.key === "ArrowUp") { ev.preventDefault(); ev.stopPropagation(); moveSelection(-1); }
        else if (ev.key === "Enter") { ev.preventDefault(); ev.stopPropagation(); activate(selectedIndex); }
        else if (ev.key === "Backspace") { ev.preventDefault(); ev.stopPropagation(); callFolder("folder.up"); }
      }

      btnBack.addEventListener("click", () => callFolder("folder.back"));
      btnForward.addEventListener("click", () => callFolder("folder.forward"));
      btnUp.addEventListener("click", () => callFolder("folder.up"));
      btnRefresh.addEventListener("click", () => callFolder("folder.refresh"));
      btnGo.addEventListener("click", navigateFromInput);
      pathInput.addEventListener("keydown", ev => {
        if (ev.key === "Enter") { ev.preventDefault(); navigateFromInput(); }
        ev.stopPropagation();
      });
      btnExplorer.addEventListener("click", () => {
        QL.bridge.call("folder.openExplorer", { path: state.currentDirectory || "" }).catch(() => {});
      });
      table.body.addEventListener("keydown", onTableKey);

      applyState(state);
      table.body.focus();
      ctx.reportRendered();

      return {
        handlesArrows: () => true,
        dispose() {
          table.body.removeEventListener("keydown", onTableKey);
          table.dispose();
        },
      };
    },
  };

  /* ---------------- CSV / TSV ---------------- */
  QL.views.csv = {
    mount(container, data, ctx) {
      const root = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      root.appendChild(el("div", { class: "vt-summary", text: data.summary || "" }));
      if (data.notice) root.appendChild(el("div", { class: "vt-notice", text: data.notice }));
      const tableHost = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      root.appendChild(tableHost);
      container.appendChild(root);

      const headers = data.headers || [];
      let table = null;
      let destroyed = false;

      function build(rows) {
        if (destroyed) return;
        table = QL.util.createVirtualTable(tableHost, {
          columns: headers.map((h, i) => ({ title: h || ("列" + (i + 1)), width: 140 })),
          rowHeight: 24,
          rowCount: rows.length,
          getRow(i) {
            const row = rows[i] || [];
            const cells = headers.map((_, c) => row[c] != null ? String(row[c]) : "");
            return { cells, titles: cells };
          },
        });
        ctx.reportRendered();
      }

      (async () => {
        try {
          const res = await fetch(data.rowsUrl, { cache: "no-store" });
          const rows = await res.json();
          build(Array.isArray(rows) ? rows : []);
        } catch (err) {
          tableHost.appendChild(el("div", { class: "vt-empty", text: "读取表格失败：" + (err && err.message || err) }));
          ctx.reportRendered();
        }
      })();

      return {
        dispose() {
          destroyed = true;
          if (table) table.dispose();
        },
      };
    },
  };

  /* ---------------- 压缩包 ---------------- */
  QL.views.archive = {
    mount(container, data, ctx) {
      if (data.error && !data.entriesUrl) {
        const view = el("div", { class: "info-view" },
          el("div", { class: "info-icon", text: "📦" }),
          el("div", { class: "info-title", text: "无法读取压缩包" }),
          el("div", { class: "info-msg", text: data.error }));
        container.appendChild(view);
        ctx.reportRendered();
        return {};
      }

      const root = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      root.appendChild(el("div", { class: "vt-summary", text: data.summary || "" }));
      if (data.notice) root.appendChild(el("div", { class: "vt-notice", text: data.notice }));
      const tableHost = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      root.appendChild(tableHost);
      container.appendChild(root);

      let table = null;
      let destroyed = false;

      (async () => {
        try {
          const res = await fetch(data.entriesUrl, { cache: "no-store" });
          const rows = await res.json();
          if (destroyed) return;
          const list = Array.isArray(rows) ? rows : [];
          table = QL.util.createVirtualTable(tableHost, {
            columns: [
              { title: "路径", flex: 1, width: 360 },
              { title: "类型", width: 70 },
              { title: "大小", width: 90, align: "right" },
              { title: "压缩后", width: 90, align: "right" },
              { title: "修改时间", width: 130 },
            ],
            rowHeight: 24,
            rowCount: list.length,
            getRow(i) {
              const row = list[i];
              if (!row) return ["", "", "", "", ""];
              return {
                cells: [row.path, row.kindText, row.sizeText, row.compressedText, row.modifiedText],
                titles: [row.path, row.kindText, row.sizeText, row.compressedText, row.modifiedText],
              };
            },
          });
          ctx.reportRendered();
        } catch (err) {
          tableHost.appendChild(el("div", { class: "vt-empty", text: "读取压缩包列表失败：" + (err && err.message || err) }));
          ctx.reportRendered();
        }
      })();

      return {
        dispose() {
          destroyed = true;
          if (table) table.dispose();
        },
      };
    },
  };
})();
