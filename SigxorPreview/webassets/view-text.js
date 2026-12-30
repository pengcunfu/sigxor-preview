/* 文本 / 代码编辑器（叠加高亮层）、Markdown 双视图、本地网页双视图 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  QL.createTextEditor = function (container, data, ctx) {
    const encodings = data.encodings || [];
    let encodingIndex = 0;
    let dirty = false;
    let loaded = false;
    let editMode = false;
    let wordWrap = data.wordWrap !== false;
    let fontSize = Number(data.fontSize) || 13;
    let destroyed = false;
    let search = null;

    const status = el("span", { class: "status" });
    const btnEdit = el("button", { class: "btn", text: "编辑模式", title: "切换编辑模式" });
    const btnSave = el("button", { class: "btn primary", text: "保存", disabled: true });
    const encSelect = el("select", { class: "input", title: "编码" });
    encodings.forEach((enc, i) => encSelect.appendChild(el("option", { value: String(i), text: enc.name })));
    const btnWrap = el("button", { class: "btn", text: "自动换行" });

    const toolbar = el("div", { class: "tb" });
    if (data.allowEdit) toolbar.appendChild(el("span", { class: "row gap-6" }, btnEdit, btnSave));
    toolbar.appendChild(encSelect);
    toolbar.appendChild(btnWrap);
    toolbar.appendChild(el("span", { class: "spacer" }));
    toolbar.appendChild(status);

    const backCode = el("code");
    const back = el("pre", { class: "code-back" }, backCode);
    const ta = el("textarea", { class: "code-input", spellcheck: "false", autocomplete: "off", wrap: "off" });
    const codeView = el("div", { class: "code-view" }, back, ta);
    const root = el("div", { class: "editor-root" }, toolbar, codeView);
    container.appendChild(root);

    function applyFont() {
      const family = String(data.fontFamily || "Consolas").replace(/"/g, "");
      codeView.style.setProperty("--editor-font", `"${family}", Consolas, "Courier New", monospace`);
      codeView.style.setProperty("--editor-size", fontSize + "px");
    }
    function applyWrap() {
      codeView.classList.toggle("wrap", wordWrap);
      btnWrap.classList.toggle("active", wordWrap);
      ta.wrap = wordWrap ? "soft" : "off";
    }
    function applyReadOnly() {
      codeView.classList.toggle("readonly", !editMode);
      ta.readOnly = !editMode;
      btnEdit.classList.toggle("active", editMode);
      btnEdit.textContent = editMode ? "退出编辑" : "编辑模式";
      if (ctx && ctx.setEditMode) ctx.setEditMode(editMode);
    }
    function setDirty(value) {
      dirty = !!value;
      btnSave.disabled = !dirty;
      if (dirty) status.textContent = "未保存";
      else if (status.textContent === "未保存") status.textContent = "";
    }
    function updateHighlight() {
      if (destroyed) return;
      backCode.innerHTML = QL.highlight(ta.value, data.highlight || "");
      if (search && search.query) search.refresh();
    }
    function getSearch() {
      if (search) return search;
      search = QL.createDomSearch(backCode, {
        ignore: "script,style,.find-bar",
        onScroll(mark) {
          const backRect = back.getBoundingClientRect();
          const markRect = mark.getBoundingClientRect();
          const contentTop = markRect.top - backRect.top + back.scrollTop;
          const height = markRect.height || 18;
          const target = Math.max(0, contentTop - (back.clientHeight || 300) / 2 + height / 2);
          if (editMode) {
            ta.scrollTop = target;
            syncScroll();
          } else {
            back.scrollTop = target;
          }
        },
      });
      return search;
    }
    const updateHighlightDebounced = QL.util.debounce(updateHighlight, 120);

    function syncScroll() {
      back.scrollTop = ta.scrollTop;
      back.scrollLeft = ta.scrollLeft;
    }
    function onInput() {
      if (!loaded) return;
      setDirty(true);
      updateHighlightDebounced();
    }
    function onScroll() {
      if (editMode) syncScroll();
    }
    function onWheel(ev) {
      if (!ev.ctrlKey) return;
      ev.preventDefault();
      fontSize = Math.max(8, Math.min(72, fontSize + (ev.deltaY < 0 ? 1 : -1)));
      applyFont();
      QL.bridge.call("text.zoom", { size: fontSize }).catch(() => {});
    }
    function onKeyDown(ev) {
      if (ev.key === "Tab" && editMode && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
        ev.preventDefault();
        const start = ta.selectionStart;
        const end = ta.selectionEnd;
        ta.value = ta.value.slice(0, start) + "\t" + ta.value.slice(end);
        ta.selectionStart = ta.selectionEnd = start + 1;
        onInput();
      }
    }
    function onEditToggle() {
      if (!data.allowEdit) return;
      editMode = !editMode;
      applyReadOnly();
      if (editMode) {
        ta.focus();
        syncScroll();
      }
    }
    async function save() {
      if (!data.allowEdit) return false;
      try {
        status.textContent = "正在保存…";
        const res = await fetch(data.saveUrl, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ text: ta.value, encodingIndex }),
        });
        const json = await res.json();
        if (!json.ok) {
          status.textContent = json.error || "保存失败";
          return false;
        }
        setDirty(false);
        status.textContent = "已保存";
        return true;
      } catch (err) {
        status.textContent = "保存失败：" + (err && err.message || err);
        return false;
      }
    }

    btnEdit.addEventListener("click", onEditToggle);
    btnSave.addEventListener("click", () => save());
    btnWrap.addEventListener("click", () => { wordWrap = !wordWrap; applyWrap(); });
    encSelect.addEventListener("change", () => {
      encodingIndex = Number(encSelect.value) || 0;
      if (loaded) setDirty(true);
    });
    ta.addEventListener("input", onInput);
    ta.addEventListener("scroll", onScroll, { passive: true });
    codeView.addEventListener("wheel", onWheel, { passive: false });
    ta.addEventListener("keydown", onKeyDown);

    applyFont();
    applyWrap();
    if (data.allowEdit) applyReadOnly();
    else {
      codeView.classList.add("readonly");
      ta.readOnly = true;
      btnEdit.remove();
      btnSave.remove();
    }

    const ready = (async () => {
      try {
        const res = await fetch(data.textUrl, { cache: "no-store" });
        const json = await res.json();
        if (json.error) {
          status.textContent = json.error;
          return;
        }
        ta.value = json.text || "";
        encodingIndex = Number(json.encodingIndex) || 0;
        encSelect.value = String(encodingIndex);
        updateHighlight();
        loaded = true;
        setDirty(false);
        status.textContent = "";
        syncScroll();
      } catch (err) {
        status.textContent = "读取失败：" + (err && err.message || err);
      }
    })();

    return {
      root,
      ready,
      getText: () => ta.value,
      getSearch,
      isDirty: () => dirty,
      save,
      destroy() {
        if (destroyed) return;
        destroyed = true;
        if (search) search.clear();
        if (editMode && ctx && ctx.setEditMode) ctx.setEditMode(false);
        ta.removeEventListener("input", onInput);
        ta.removeEventListener("scroll", onScroll);
        codeView.removeEventListener("wheel", onWheel);
        ta.removeEventListener("keydown", onKeyDown);
      },
    };
  };

  /* ---------------- 文本 / 代码 ---------------- */
  QL.views.text = {
    mount(container, data, ctx) {
      const editor = QL.createTextEditor(container, data, ctx);
      editor.ready.then(() => ctx.reportRendered());
      return {
        isDirty: editor.isDirty,
        save: editor.save,
        createSearch: () => editor.getSearch(),
        dispose: editor.destroy,
      };
    },
  };

  /* ---------------- Markdown ---------------- */
  QL.views.markdown = {
    mount(container, data, ctx) {
      const btnRender = el("button", { text: "渲染" });
      const btnSource = el("button", { text: "源码" });
      const btnOutline = el("button", { class: "btn", text: "大纲", title: "显示 / 隐藏大纲" });
      const errorEl = el("span", { class: "error" });
      const toolbar = el("div", { class: "tb" },
        el("div", { class: "seg" }, btnRender, btnSource), btnOutline, errorEl);

      const outlinePane = el("aside", { class: "md-outline" });
      const sourcePane = el("div", { class: "md-main" });
      const renderPane = el("div", { class: "md-pane hidden" });
      const bodyWrap = el("div", { class: "md-body-wrap" }, outlinePane, sourcePane, renderPane);
      const root = el("div", { class: "md-root" }, toolbar, bodyWrap);
      container.appendChild(root);

      const editor = QL.createTextEditor(sourcePane, data.source, ctx);
      editor.ready.then(() => ctx.reportRendered());

      const renderSearch = QL.createDomSearch(renderPane, {
        ignore: "script,style,.find-bar",
      });

      let renderedMode = false;
      let outlineVisible = true;
      let outlineItems = [];
      let renderSeq = 0;
      let scrollRaf = 0;

      function setOutlineActive(index) {
        outlineItems.forEach((entry, i) => entry.item.classList.toggle("active", i === index));
      }

      function updateOutlineActive() {
        if (!renderedMode || !outlineItems.length) return;
        const paneTop = renderPane.getBoundingClientRect().top + 24;
        let active = 0;
        for (let i = 0; i < outlineItems.length; i++) {
          if (outlineItems[i].heading.getBoundingClientRect().top <= paneTop) active = i;
          else break;
        }
        setOutlineActive(active);
      }

      function buildOutline() {
        outlinePane.innerHTML = "";
        outlineItems = [];
        const headings = Array.from(renderPane.querySelectorAll(
          ".md-body h1, .md-body h2, .md-body h3, .md-body h4, .md-body h5, .md-body h6"));
        if (!headings.length) {
          outlinePane.appendChild(el("div", { class: "md-outline-empty", text: "没有标题" }));
          return;
        }
        const baseLevel = Math.min(...headings.map(h => Number(h.tagName[1]) || 1));
        headings.forEach((heading, index) => {
          if (!heading.id) heading.id = "md-heading-" + index;
          const text = (heading.textContent || "").trim();
          if (!text) return;
          const level = Number(heading.tagName[1]) || 1;
          const item = el("button", {
            class: "md-outline-item",
            title: text,
            text,
            style: { paddingLeft: (10 + (level - baseLevel) * 12) + "px" },
          });
          item.addEventListener("click", () => {
            heading.scrollIntoView({ behavior: "smooth", block: "start" });
          });
          outlinePane.appendChild(item);
          outlineItems.push({ item, heading });
        });
        if (!outlineItems.length) {
          outlinePane.appendChild(el("div", { class: "md-outline-empty", text: "没有标题" }));
          return;
        }
        updateOutlineActive();
      }

      function applyOutlineVisibility() {
        outlinePane.classList.toggle("hidden", !renderedMode || !outlineVisible);
        btnOutline.classList.toggle("active", outlineVisible);
        btnOutline.disabled = !renderedMode;
      }

      renderPane.addEventListener("scroll", () => {
        if (scrollRaf) return;
        scrollRaf = requestAnimationFrame(() => { scrollRaf = 0; updateOutlineActive(); });
      }, { passive: true });

      function fixLinks(pane) {
        pane.querySelectorAll("img").forEach(img => {
          const src = img.getAttribute("src");
          if (src && !/^(https?:|data:|blob:)/i.test(src))
            img.src = new URL(src, "https://content.local/").href;
        });
        pane.querySelectorAll("a").forEach(a => {
          a.addEventListener("click", ev => {
            const href = a.getAttribute("href") || "";
            if (href.startsWith("#")) return;
            ev.preventDefault();
            if (/^https?:\/\//i.test(href))
              QL.bridge.call("app.openExternal", { url: href }).catch(() => {});
          });
        });
      }

      async function renderHtml() {
        if (!data.canRender) return;
        const seq = ++renderSeq;
        errorEl.textContent = "";
        renderPane.innerHTML = '<div class="loading-view"><div class="spinner"></div><span>正在渲染…</span></div>';
        try {
          await editor.ready;
          if (!renderedMode || seq !== renderSeq) return;
          const res = await fetch(data.renderUrl, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ text: editor.getText() }),
          });
          const json = await res.json();
          if (!renderedMode || seq !== renderSeq) return;
          if (json.error) {
            errorEl.textContent = json.error;
            renderPane.innerHTML = '<div class="office-center"><div class="info-title">渲染失败</div><div class="info-msg"></div></div>';
            renderPane.querySelector(".info-msg").textContent = json.error;
            buildOutline();
            return;
          }
          renderPane.innerHTML = '<div class="md-body">' + (json.html || "") + "</div>";
          fixLinks(renderPane);
          buildOutline();
          if (ctx.refreshFind) ctx.refreshFind();
        } catch (err) {
          if (seq !== renderSeq) return;
          errorEl.textContent = String(err && err.message || err);
        }
      }

      function setMode(rendered) {
        if (rendered && !data.canRender) rendered = false;
        renderedMode = rendered;
        btnRender.classList.toggle("active", rendered);
        btnSource.classList.toggle("active", !rendered);
        sourcePane.classList.toggle("hidden", rendered);
        renderPane.classList.toggle("hidden", !rendered);
        applyOutlineVisibility();
        if (rendered) renderHtml();
        if (ctx.refreshFind) ctx.refreshFind();
      }

      btnRender.addEventListener("click", () => { if (data.canRender) setMode(true); });
      btnSource.addEventListener("click", () => setMode(false));
      btnOutline.addEventListener("click", () => {
        outlineVisible = !outlineVisible;
        applyOutlineVisibility();
      });
      if (!data.canRender) {
        btnRender.disabled = true;
        btnRender.title = data.renderError || "当前不可渲染";
        if (data.renderError) errorEl.textContent = data.renderError;
      }

      // 默认渲染视图（不可渲染时退回源码）
      setMode(!!data.canRender);

      return {
        isDirty: editor.isDirty,
        save: editor.save,
        createSearch: () => (renderedMode ? renderSearch : editor.getSearch()),
        dispose() {
          renderSeq++;
          renderSearch.clear();
          editor.destroy();
        },
      };
    },
  };

  /* ---------------- 本地网页 ---------------- */
  QL.views.web = {
    mount(container, data, ctx) {
      const btnRender = el("button", { text: "渲染" });
      const btnSource = el("button", { text: "查看源码", class: "active" });
      const errorEl = el("span", { class: "error" });
      const toolbar = el("div", { class: "tb" }, el("div", { class: "seg" }, btnRender, btnSource), errorEl);
      const sourcePane = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
      const frame = el("iframe", {
        class: "frame-pane hidden",
        sandbox: "allow-scripts allow-same-origin allow-forms allow-modals allow-popups",
      });
      const root = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } }, toolbar, sourcePane, frame);
      container.appendChild(root);

      const editor = QL.createTextEditor(sourcePane, data.source, ctx);
      editor.ready.then(() => ctx.reportRendered());

      let frameLoaded = false;
      function setMode(rendered) {
        btnRender.classList.toggle("active", rendered);
        btnSource.classList.toggle("active", !rendered);
        sourcePane.classList.toggle("hidden", rendered);
        frame.classList.toggle("hidden", !rendered);
        if (rendered && data.canRender && !frameLoaded) {
          frame.src = data.renderUrl + (data.renderUrl.includes("?") ? "&" : "?") + "__t=" + Date.now();
          frameLoaded = true;
        }
      }

      btnRender.addEventListener("click", () => { if (data.canRender) setMode(true); });
      btnSource.addEventListener("click", () => setMode(false));
      if (!data.canRender) {
        btnRender.disabled = true;
        btnRender.title = data.renderError || "当前不可渲染";
        if (data.renderError) errorEl.textContent = data.renderError;
      }

      return {
        dispose() {
          editor.destroy();
          frame.src = "about:blank";
        },
      };
    },
  };
})();
