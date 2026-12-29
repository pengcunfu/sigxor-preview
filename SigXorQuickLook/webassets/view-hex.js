/* 十六进制查看 / 编辑视图：虚拟滚动 + 分页读取，写操作经消息回传 .NET 的 HexDocument */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  function formatSize(bytes) {
    if (bytes < 0) return "";
    const units = ["B", "KB", "MB", "GB", "TB"];
    let value = bytes, unit = 0;
    while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
    return unit === 0 ? bytes + " B" : value.toFixed(2).replace(/\.?0+$/, "") + " " + units[unit];
  }

  QL.views.hex = {
    mount(container, data, ctx) {
      let length = Number(data.length) || 0;
      const bytesPerRow = Math.max(1, Number(data.bytesPerRow) || 16);
      const fontSize = Number(data.fontSize) || 14;
      const rowHeight = Math.max(14, Math.round(fontSize * 1.5));
      const PAGE_BYTES = 65536;
      const rowsPerPage = Math.max(1, Math.floor(PAGE_BYTES / bytesPerRow));
      const pageBytes = rowsPerPage * bytesPerRow;

      let caret = 0;
      let anchor = 0;
      let insertMode = false;
      let dirty = false;
      let pendingNibble = null;
      let destroyed = false;
      let dragging = false;
      const pageCache = new Map();
      const pendingPages = new Map();

      /* ---------- 工具栏 ---------- */
      const searchInput = el("input", { class: "input w-180", placeholder: "十六进制搜索，如 48 65 6C", title: "十六进制搜索，如 48 65 6C 或 48656C" });
      const btnFind = el("button", { class: "btn", text: "查找" });
      const btnPrev = el("button", { class: "btn", text: "上一个" });
      const gotoInput = el("input", { class: "input w-100", placeholder: "偏移 0x10", title: "跳转偏移：0x 前缀为十六进制，否则十进制" });
      const btnGoto = el("button", { class: "btn", text: "跳转" });
      const copyFormat = el("select", { class: "input", title: "复制格式" });
      [["Hex 字符串", 0], ["ASCII 文本", 1], ["C 数组", 2]].forEach(([label, value]) =>
        copyFormat.appendChild(el("option", { value: String(value), text: label })));
      const btnCopy = el("button", { class: "btn", text: "复制" });
      const modeText = el("span", { class: "status", text: "覆盖模式" });
      const btnMode = el("button", { class: "btn", text: "切换模式", title: "插入 / 覆盖模式（Insert）" });
      const btnSave = el("button", { class: "btn primary", text: "保存", disabled: true });
      const statusText = el("span", { class: "status" });

      const toolbar = el("div", { class: "tb" },
        searchInput, btnFind, btnPrev, gotoInput, btnGoto,
        el("span", { class: "sep" }), copyFormat, btnCopy,
        el("span", { class: "sep" }), modeText, btnMode,
        btnSave, el("span", { class: "spacer" }), statusText);

      /* ---------- 主体 ---------- */
      const spacer = el("div", { class: "hex-spacer" });
      const rowsEl = el("div", { class: "hex-rows" });
      const body = el("div", { class: "hex-body", tabindex: "0", style: { "--hex-size": fontSize + "px", "--hex-row-h": rowHeight + "px" } }, spacer, rowsEl);
      const root = el("div", { class: "hex-root" }, toolbar, body);
      container.appendChild(root);

      function rowCount() { return Math.max(1, Math.ceil(length / bytesPerRow)); }

      function updateStatus() {
        const sel = Math.abs(caret - anchor);
        statusText.textContent = `大小 ${formatSize(length)} · 偏移 0x${caret.toString(16).toUpperCase()}` +
          (sel > 0 ? ` · 选中 ${sel} 字节` : "");
      }
      function updateMode() {
        modeText.textContent = insertMode ? "插入模式" : "覆盖模式";
        modeText.style.color = insertMode ? "var(--accent)" : "";
      }
      function updateSaveState() {
        btnSave.disabled = !dirty;
        updateStatus();
      }

      /* ---------- 分页读取 ---------- */
      function pageOf(offset) { return Math.floor(offset / pageBytes); }

      function ensurePage(pageIdx) {
        if (pageCache.has(pageIdx)) return Promise.resolve(pageCache.get(pageIdx));
        if (pendingPages.has(pageIdx)) return pendingPages.get(pageIdx);
        const offset = pageIdx * pageBytes;
        const count = Math.min(pageBytes, length - offset);
        if (count <= 0) return Promise.resolve(null);
        const promise = (async () => {
          try {
            const res = await QL.bridge.call("hex.read", { offset, count });
            if (destroyed || res.cancelled) return null;
            const bytes = new Uint8Array(Math.floor(res.hex.length / 2));
            for (let i = 0; i < bytes.length; i++)
              bytes[i] = parseInt(res.hex.substr(i * 2, 2), 16);
            const edited = new Uint8Array(bytes.length);
            (res.edited || []).forEach(range => {
              for (let i = range[0]; i < range[0] + range[1] && i < edited.length; i++) edited[i] = 1;
            });
            const entry = { offset: res.offset, bytes, edited };
            pageCache.set(pageIdx, entry);
            if (res.length !== length) length = res.length;
            dirty = !!res.dirty;
            updateSaveState();
            return entry;
          } catch (err) {
            statusText.textContent = "读取失败：" + (err && err.message || err);
            return null;
          } finally {
            pendingPages.delete(pageIdx);
          }
        })();
        pendingPages.set(pageIdx, promise);
        return promise;
      }

      function invalidatePages() { pageCache.clear(); }

      /* ---------- 渲染 ---------- */
      let renderQueued = false;
      function renderRows() {
        if (destroyed) return;
        if (renderQueued) return;
        renderQueued = true;
        requestAnimationFrame(() => {
          renderQueued = false;
          if (destroyed) return;
          drawRows();
        });
      }

      function drawRows() {
        const viewport = body.clientHeight || 300;
        const scrollTop = body.scrollTop;
        const start = Math.max(0, Math.floor(scrollTop / rowHeight) - 2);
        const visible = Math.ceil(viewport / rowHeight) + 4;
        const total = rowCount();
        const end = Math.min(total, start + visible);
        spacer.style.height = (total * rowHeight + 8) + "px";
        rowsEl.style.transform = `translateY(${start * rowHeight + 4}px)`;

        const selStart = Math.min(anchor, caret);
        const selEnd = Math.max(anchor, caret);
        let html = "";
        for (let r = start; r < end; r++) {
          const rowOffset = r * bytesPerRow;
          const pageIdx = pageOf(rowOffset);
          const page = pageCache.get(pageIdx);
          const offsetHtml = `<span class="hex-off">${rowOffset.toString(16).toUpperCase().padStart(8, "0")}</span>`;
          if (!page) {
            ensurePage(pageIdx).then(entry => { if (entry && !destroyed) renderRows(); });
            html += `<div class="hex-row">${offsetHtml}<span class="hex-off">…</span></div>`;
            continue;
          }
          let bytesHtml = "";
          let asciiHtml = "";
          for (let c = 0; c < bytesPerRow; c++) {
            const off = rowOffset + c;
            if (off >= length) {
              bytesHtml += '<span class="hex-byte">  </span>';
              asciiHtml += '<span class="hex-asc"> </span>';
              continue;
            }
            const idx = off - page.offset;
            const b = idx >= 0 && idx < page.bytes.length ? page.bytes[idx] : 0;
            const selected = off >= selStart && off < selEnd;
            const isCaret = off === caret;
            let cls = "hex-byte";
            if (page.edited && page.edited[idx]) cls += " edited";
            if (selected) cls += " sel";
            if (isCaret) cls += " caret";
            bytesHtml += `<span class="${cls}" data-offset="${off}">${b.toString(16).toUpperCase().padStart(2, "0")}</span>`;
            let ch = ".";
            if (b >= 0x20 && b <= 0x7E) ch = String.fromCharCode(b);
            if (ch === "&") ch = "&amp;";
            else if (ch === "<") ch = "&lt;";
            else if (ch === ">") ch = "&gt;";
            let acls = "hex-asc";
            if (selected) acls += " sel";
            if (isCaret) acls += " caret";
            asciiHtml += `<span class="${acls}" data-offset="${off}">${ch}</span>`;
          }
          html += `<div class="hex-row">${offsetHtml}<span class="hex-bytes">${bytesHtml}</span><span class="hex-ascii">${asciiHtml}</span></div>`;
        }
        rowsEl.innerHTML = html;
      }

      function scrollToOffset(offset) {
        const row = Math.floor(offset / bytesPerRow);
        const top = row * rowHeight;
        const viewTop = body.scrollTop;
        const viewHeight = body.clientHeight || 300;
        if (top < viewTop) body.scrollTop = top;
        else if (top + rowHeight > viewTop + viewHeight) body.scrollTop = top + rowHeight - viewHeight;
      }

      /* ---------- 编辑操作 ---------- */
      function moveCaret(offset, extend) {
        pendingNibble = null;
        caret = Math.max(0, Math.min(length, offset));
        if (!extend) anchor = caret;
        updateStatus();
        scrollToOffset(caret);
        renderRows();
      }

      async function writeByteAt(offset, value) {
        const hex = value.toString(16).toUpperCase().padStart(2, "0");
        try {
          const res = await QL.bridge.call("hex.write", { offset, hex, insert: insertMode });
          if (destroyed) return;
          length = res.length;
          dirty = !!res.dirty;
          invalidatePages();
          caret = Math.min(length, offset + 1);
          anchor = caret;
          updateSaveState();
          scrollToOffset(caret);
          renderRows();
        } catch (err) {
          statusText.textContent = String(err && err.message || err);
        }
      }

      async function deleteRange(offset, count) {
        if (count <= 0) return;
        try {
          const res = await QL.bridge.call("hex.delete", { offset, count });
          if (destroyed) return;
          length = res.length;
          dirty = !!res.dirty;
          invalidatePages();
          caret = Math.min(length, offset);
          anchor = caret;
          updateSaveState();
          scrollToOffset(caret);
          renderRows();
        } catch (err) {
          statusText.textContent = String(err && err.message || err);
        }
      }

      function deleteSelectionOrChar(backspace) {
        const selStart = Math.min(anchor, caret);
        const selEnd = Math.max(anchor, caret);
        if (selEnd > selStart) {
          deleteRange(selStart, selEnd - selStart);
          return;
        }
        if (backspace) {
          if (caret > 0) deleteRange(caret - 1, 1);
        } else if (caret < length) {
          deleteRange(caret, 1);
        }
      }

      function onHexDigit(digit) {
        if (caret >= length && !insertMode) return;
        if (pendingNibble === null) {
          pendingNibble = digit;
          return;
        }
        const value = (pendingNibble << 4) | digit;
        pendingNibble = null;
        writeByteAt(caret, value);
      }

      async function findNext(forward) {
        const pattern = searchInput.value.trim();
        if (!pattern) return;
        try {
          const res = await QL.bridge.call("hex.find", {
            pattern,
            from: forward ? Math.min(caret + 1, length) : caret,
            direction: forward ? 1 : -1,
          });
          if (destroyed) return;
          if (!res || !res.found) {
            statusText.textContent = "未找到匹配内容";
            return;
          }
          anchor = res.offset;
          caret = res.offset + res.length;
          pendingNibble = null;
          statusText.textContent = `找到于 0x${res.offset.toString(16).toUpperCase()}`;
          scrollToOffset(res.offset);
          renderRows();
          body.focus();
        } catch (err) {
          statusText.textContent = String(err && err.message || err);
        }
      }

      function gotoOffset() {
        const text = gotoInput.value.trim();
        if (!text) return;
        let offset;
        if (/^0x/i.test(text)) offset = parseInt(text.slice(2), 16);
        else offset = parseInt(text, 10);
        if (!Number.isFinite(offset)) { statusText.textContent = "偏移格式无效"; return; }
        offset = Math.max(0, Math.min(length, offset));
        anchor = caret = offset;
        pendingNibble = null;
        statusText.textContent = `已跳转到 0x${offset.toString(16).toUpperCase()}`;
        scrollToOffset(offset);
        renderRows();
        body.focus();
      }

      async function copySelection() {
        const selStart = Math.min(anchor, caret);
        const selEnd = Math.max(anchor, caret);
        if (selEnd <= selStart) { statusText.textContent = "没有选中内容"; return; }
        try {
          await QL.bridge.call("hex.copy", {
            offset: selStart,
            count: selEnd - selStart,
            format: Number(copyFormat.value) || 0,
          });
          statusText.textContent = `已复制 ${selEnd - selStart} 字节`;
        } catch (err) {
          statusText.textContent = String(err && err.message || err);
        }
      }

      async function save() {
        if (!dirty) return;
        try {
          const res = await QL.bridge.call("hex.save", {});
          if (res && res.ok) {
            dirty = false;
            if (typeof res.length === "number") length = res.length;
            updateSaveState();
            statusText.textContent = "已保存";
          } else {
            statusText.textContent = "保存失败：" + (res && res.error || "未知错误");
          }
        } catch (err) {
          statusText.textContent = "保存失败：" + (err && err.message || err);
        }
      }

      /* ---------- 事件 ---------- */
      function onMouseDown(ev) {
        if (ev.button !== 0) return;
        const target = ev.target.closest("[data-offset]");
        if (!target) return;
        ev.preventDefault();
        body.focus();
        pendingNibble = null;
        const offset = Number(target.dataset.offset);
        if (!ev.shiftKey) anchor = offset;
        caret = offset;
        dragging = true;
        updateStatus();
        renderRows();
      }
      function onMouseMove(ev) {
        if (!dragging) return;
        const target = document.elementFromPoint(ev.clientX, ev.clientY);
        const cell = target && target.closest ? target.closest("[data-offset]") : null;
        if (!cell) return;
        const offset = Number(cell.dataset.offset);
        if (offset !== caret) {
          caret = offset;
          updateStatus();
          renderRows();
        }
      }
      function onMouseUp() { dragging = false; }

      function onKeyDown(ev) {
        if (ev.ctrlKey && !ev.altKey) {
          if (ev.key === "a" || ev.key === "A") {
            ev.preventDefault(); ev.stopPropagation();
            anchor = 0; caret = length; pendingNibble = null;
            updateStatus(); renderRows();
            return;
          }
          if (ev.key === "c" || ev.key === "C") {
            ev.preventDefault(); ev.stopPropagation();
            copySelection();
            return;
          }
          if (ev.key === "s" || ev.key === "S") {
            ev.preventDefault(); ev.stopPropagation();
            save();
            return;
          }
          return;
        }

        let handled = true;
        const extend = ev.shiftKey;
        switch (ev.key) {
          case "ArrowLeft": moveCaret(caret - 1, extend); break;
          case "ArrowRight": moveCaret(caret + 1, extend); break;
          case "ArrowUp": moveCaret(caret - bytesPerRow, extend); break;
          case "ArrowDown": moveCaret(caret + bytesPerRow, extend); break;
          case "Home": moveCaret(caret - (caret % bytesPerRow), extend); break;
          case "End": moveCaret(caret - (caret % bytesPerRow) + bytesPerRow - 1, extend); break;
          case "PageUp": moveCaret(caret - bytesPerRow * Math.max(1, Math.floor((body.clientHeight || 300) / rowHeight)), extend); break;
          case "PageDown": moveCaret(caret + bytesPerRow * Math.max(1, Math.floor((body.clientHeight || 300) / rowHeight)), extend); break;
          case "Insert":
            insertMode = !insertMode;
            updateMode();
            break;
          case "Delete": deleteSelectionOrChar(false); break;
          case "Backspace": deleteSelectionOrChar(true); break;
          default:
            if (/^[0-9a-fA-F]$/.test(ev.key)) onHexDigit(parseInt(ev.key, 16));
            else handled = false;
        }
        if (handled) {
          ev.preventDefault();
          ev.stopPropagation();
        }
      }

      btnFind.addEventListener("click", () => findNext(true));
      btnPrev.addEventListener("click", () => findNext(false));
      searchInput.addEventListener("keydown", ev => {
        if (ev.key === "Enter") { ev.preventDefault(); findNext(!ev.shiftKey); }
        ev.stopPropagation();
      });
      btnGoto.addEventListener("click", gotoOffset);
      gotoInput.addEventListener("keydown", ev => {
        if (ev.key === "Enter") { ev.preventDefault(); gotoOffset(); }
        ev.stopPropagation();
      });
      btnCopy.addEventListener("click", copySelection);
      btnMode.addEventListener("click", () => { insertMode = !insertMode; updateMode(); body.focus(); });
      btnSave.addEventListener("click", save);

      body.addEventListener("mousedown", onMouseDown);
      body.addEventListener("mousemove", onMouseMove);
      document.addEventListener("mouseup", onMouseUp);
      body.addEventListener("keydown", onKeyDown);
      body.addEventListener("scroll", renderRows, { passive: true });

      updateMode();
      updateSaveState();
      body.focus();
      renderRows();
      ctx.reportRendered();

      return {
        handlesArrows: () => true,
        dispose() {
          destroyed = true;
          document.removeEventListener("mouseup", onMouseUp);
          body.removeEventListener("mousedown", onMouseDown);
          body.removeEventListener("mousemove", onMouseMove);
          body.removeEventListener("keydown", onKeyDown);
          body.removeEventListener("scroll", renderRows);
        },
      };
    },
  };
})();
