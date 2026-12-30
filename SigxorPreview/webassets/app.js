/* 应用入口：消息桥接、主题、主窗口逻辑与预览浮窗外壳 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const util = QL.util;
  const el = util.el;

  /* ---------------- WebView2 消息桥接 ---------------- */
  let seq = 1;
  const pending = new Map();
  const eventHandlers = {};
  const hostCalls = {};

  const bridge = {
    call(method, params) {
      return new Promise((resolve, reject) => {
        if (!window.chrome || !window.chrome.webview) {
          reject(new Error("WebView2 桥接不可用"));
          return;
        }
        const id = seq++;
        pending.set(id, { resolve, reject });
        window.chrome.webview.postMessage({ id, method, params: params === undefined ? null : params });
      });
    },
    on(event, handler) {
      (eventHandlers[event] = eventHandlers[event] || []).push(handler);
    },
    emit(event, data) {
      (eventHandlers[event] || []).forEach(fn => {
        try { fn(data); } catch (err) { console.error(err); }
      });
    },
    hostCall(method, handler) { hostCalls[method] = handler; },
  };
  QL.bridge = bridge;

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", ev => {
      const msg = ev.data;
      if (!msg || typeof msg !== "object") return;

      if (typeof msg.cid === "number") {
        const handler = hostCalls[msg.method];
        Promise.resolve()
          .then(() => handler ? handler(msg.params) : null)
          .then(result => window.chrome.webview.postMessage({ cid: msg.cid, ok: true, result }))
          .catch(err => window.chrome.webview.postMessage({ cid: msg.cid, ok: false, error: String(err && err.message || err) }));
        return;
      }

      if (typeof msg.id === "number" && pending.has(msg.id)) {
        const p = pending.get(msg.id);
        pending.delete(msg.id);
        if (msg.ok) p.resolve(msg.result);
        else p.reject(new Error(msg.error || "调用失败"));
        return;
      }

      if (msg.event) bridge.emit(msg.event, msg.data);
    });
  }

  /* ---------------- 主题 ---------------- */
  const theme = {
    dark: false,
    apply(dark) {
      theme.dark = !!dark;
      document.documentElement.dataset.theme = theme.dark ? "dark" : "light";
    },
  };
  QL.theme = theme;
  bridge.hostCall("theme.set", p => { theme.apply(p && p.dark); return null; });
  bridge.hostCall("probe.getTheme", () => {
    const cs = getComputedStyle(document.body);
    return { dark: theme.dark, background: cs.backgroundColor, text: cs.color };
  });
  bridge.hostCall("probe.click", p => {
    const node = document.querySelector(p && p.selector);
    if (!node) return false;
    node.click();
    return true;
  });
  bridge.hostCall("probe.query", p => {
    const selector = p && p.selector;
    const node = selector ? document.querySelector(selector) : null;
    if (!node) return { exists: false, count: 0, text: "" };
    return {
      exists: true,
      count: document.querySelectorAll(selector).length,
      text: (node.textContent || "").slice(0, 2000),
    };
  });

  /* ---------------- 主窗口 ---------------- */
  async function initMain() {
    util.qs("root-main").classList.remove("hidden");
    const init = await bridge.call("ui.ready", {});
    initMainUi(init || {});
  }

  function initMainUi(init) {
    theme.apply(init.dark);
    const state = { init, settings: init.settings || {} };

    function switchTab(name) {
      document.querySelectorAll(".tab-btn").forEach(b => b.classList.toggle("active", b.dataset.tab === name));
      document.querySelectorAll(".tab-panel").forEach(p => p.classList.toggle("hidden", p.id !== "tab-" + name));
    }
    document.querySelectorAll(".tab-btn").forEach(btn =>
      btn.addEventListener("click", () => switchTab(btn.dataset.tab)));

    const openSel = util.qs("open-shortcut");
    const closeSel = util.qs("close-shortcut");
    (init.shortcutKeys || []).forEach(k => {
      openSel.appendChild(el("option", { value: k.value, text: k.label }));
      closeSel.appendChild(el("option", { value: k.value, text: k.label }));
    });

    function fillSettings(s) {
      openSel.value = s.openShortcut;
      closeSel.value = s.closeShortcut;
      util.qs("font-family").value = s.textFontFamily || "";
      util.qs("text-font-size").value = String(s.textFontSize);
      util.qs("hex-font-size").value = String(s.hexFontSize);
      util.qs("bytes-per-row").value = String(s.bytesPerRow);
      util.qs("chk-backup").checked = !!s.backupEnabled;
      util.qs("chk-wrap").checked = !!s.wordWrap;
      util.qs("chk-autostart").checked = !!s.autoStartWithWindows;
      util.qs("chk-notify").checked = !!s.showNotifications;
      util.qs("chk-tray").checked = !!s.minimizeToTray;
      util.qs("chk-updates").checked = !!s.checkUpdatesOnStartup;
      util.qs("chk-dark").checked = !!s.darkMode;
      util.qs("shortcut-hint").textContent = state.init.shortcutHint || "";
    }
    fillSettings(state.settings);

    util.qs("version-text").textContent = `燧岚预览 v${init.version}`;
    util.qs("about-data-path").textContent = `数据目录：${init.dataDirectory}`;
    util.qs("btn-rollback").classList.toggle("hidden", !init.rollbackAvailable);

    const updateStatus = util.qs("update-status");
    const progressWrap = util.qs("update-progress-wrap");
    const progressBar = util.qs("update-progress");
    const btnCheck = util.qs("btn-check-update");
    const btnRollback = util.qs("btn-rollback");
    let busy = false;

    function setUpdateStatus(message, color) {
      updateStatus.textContent = message || "";
      updateStatus.style.color = color || "";
    }
    if (init.pendingUpdate) {
      setUpdateStatus(init.pendingUpdate.message, "var(--accent)");
    }

    util.qs("btn-open-file").addEventListener("click", () => bridge.call("app.openFileDialog", {}).catch(() => {}));
    util.qs("btn-exit").addEventListener("click", () => bridge.call("app.exit", {}).catch(() => {}));
    util.qs("btn-open-log").addEventListener("click", () => bridge.call("app.openFolder", { which: "log" }).catch(() => {}));
    util.qs("btn-open-data").addEventListener("click", () => bridge.call("app.openFolder", { which: "data" }).catch(() => {}));

    const saveResult = util.qs("save-result");
    util.qs("btn-save").addEventListener("click", async () => {
      const payload = {
        openShortcut: openSel.value,
        closeShortcut: closeSel.value,
        textFontFamily: util.qs("font-family").value,
        textFontSize: parseFloat(util.qs("text-font-size").value),
        hexFontSize: parseFloat(util.qs("hex-font-size").value),
        bytesPerRow: parseInt(util.qs("bytes-per-row").value, 10),
        backupEnabled: util.qs("chk-backup").checked,
        wordWrap: util.qs("chk-wrap").checked,
        autoStartWithWindows: util.qs("chk-autostart").checked,
        showNotifications: util.qs("chk-notify").checked,
        minimizeToTray: util.qs("chk-tray").checked,
        checkUpdatesOnStartup: util.qs("chk-updates").checked,
        darkMode: util.qs("chk-dark").checked,
      };
      try {
        const res = await bridge.call("settings.save", payload);
        if (!res || !res.ok) {
          saveResult.style.color = "var(--danger)";
          saveResult.textContent = (res && res.error) || "保存失败";
          return;
        }
        saveResult.style.color = "var(--success)";
        saveResult.textContent = "设置已保存并生效";
        state.settings = res.settings;
        state.init.shortcutHint = res.shortcutHint;
        fillSettings(res.settings);
        util.qs("btn-rollback").classList.toggle("hidden", !res.rollbackAvailable);
        theme.apply(res.settings.darkMode);
      } catch (err) {
        saveResult.style.color = "var(--danger)";
        saveResult.textContent = "保存失败：" + (err && err.message || err);
      }
    });

    function applyUpdateEvent(data) {
      if (!data) return;
      if (data.state === "downloading" || data.state === "applying") {
        progressWrap.classList.remove("hidden");
        progressBar.value = Number(data.progress) || 0;
      } else {
        progressWrap.classList.add("hidden");
      }
      if (data.message) {
        const color = data.state === "error" ? "var(--danger)"
          : data.state === "applying" || data.state === "up-to-date" ? "var(--success)"
          : data.state === "available" ? "var(--accent)" : "";
        setUpdateStatus(data.message, color);
      }
    }
    bridge.on("update.status", applyUpdateEvent);
    bridge.on("theme.changed", data => theme.apply(data && data.dark));
    bridge.on("update.checkRequested", () => { switchTab("about"); checkForUpdates(); });

    async function checkForUpdates() {
      if (busy) return;
      busy = true;
      btnCheck.disabled = true;
      progressWrap.classList.add("hidden");
      setUpdateStatus("正在检查更新...", "");
      try {
        const res = await bridge.call("update.check", {});
        if (!res) return;
        if (res.status === "up-to-date") {
          setUpdateStatus(res.message || "已是最新版本", "var(--success)");
          return;
        }
        if (res.status === "error") {
          setUpdateStatus("检查更新失败：" + (res.error || ""), "var(--danger)");
          return;
        }
        const choice = await util.showModal({
          title: "燧岚预览 更新",
          message: `发现新版本 v${res.version}（当前 v${init.version}）。\n\n是否立即下载并更新？更新完成后程序会自动重启。`,
          buttons: [{ label: "是", value: "yes", primary: true }, { label: "否", value: "no" }],
        });
        if (choice !== "yes") {
          setUpdateStatus(`发现新版本 v${res.version}，已跳过本次更新`, "");
          return;
        }
        const applyRes = await bridge.call("update.apply", {});
        if (applyRes && !applyRes.ok) {
          progressWrap.classList.add("hidden");
          setUpdateStatus("更新失败：" + (applyRes.error || ""), "var(--danger)");
        }
      } catch (err) {
        setUpdateStatus("检查更新失败：" + (err && err.message || err), "var(--danger)");
      } finally {
        busy = false;
        btnCheck.disabled = false;
      }
    }
    btnCheck.addEventListener("click", checkForUpdates);
    btnRollback.addEventListener("click", async () => {
      const choice = await util.showModal({
        title: "燧岚预览 回滚",
        message: `确定回滚到更新前的上一版本吗？\n\n当前版本 v${init.version} 将被替换为备份版本，程序会自动重启。`,
        buttons: [{ label: "是", value: "yes", primary: true }, { label: "否", value: "no" }],
      });
      if (choice !== "yes") return;
      try {
        const res = await bridge.call("update.rollback", {});
        if (res && !res.ok) setUpdateStatus(res.error || "没有可回滚的备份版本", "");
      } catch (err) {
        setUpdateStatus("回滚失败：" + (err && err.message || err), "var(--danger)");
      }
    });
  }

  /* ---------------- 预览浮窗 ---------------- */
  async function initPreview() {
    util.qs("root-preview").classList.remove("hidden");
    const contentEl = util.qs("pv-content");
    let current = null;
    let lastState = null;
    let editMode = false;
    let inputFocused = false;
    let lastSentEdit = false;

    const findBar = QL.createFindBar(util.qs("root-preview"), {
      getSearch: () => (current && current.controller && current.controller.createSearch)
        ? current.controller.createSearch()
        : null,
      onOpen: () => bridge.call("preview.findState", { open: true }).catch(() => {}),
      onClose: () => {
        bridge.call("preview.findState", { open: false }).catch(() => {});
        pushFocusState(true);
      },
    });

    function computeInputFocused() {
      const active = document.activeElement;
      if (!active) return false;
      if (active.tagName === "INPUT" || active.tagName === "TEXTAREA" || active.tagName === "SELECT") return true;
      return !!active.isContentEditable;
    }
    function pushFocusState(force) {
      const now = computeInputFocused();
      if (!force && now === inputFocused && editMode === lastSentEdit) return;
      inputFocused = now;
      lastSentEdit = editMode;
      bridge.call("preview.focusState", { inputFocused: now, editMode }).catch(() => {});
    }
    document.addEventListener("focusin", () => setTimeout(() => pushFocusState(), 0), true);
    document.addEventListener("focusout", () => setTimeout(() => pushFocusState(), 0), true);

    function disposeCurrent() {
      if (current && current.controller && current.controller.dispose) {
        try { current.controller.dispose(); } catch (err) { console.error(err); }
      }
      current = null;
    }

    function renderState(state) {
      if (!state) return;
      lastState = state;
      if (typeof state.dark === "boolean") theme.apply(state.dark);
      util.setText("pv-title", state.title || "");
      util.setText("pv-subtitle", state.subtitle || "");
      util.setText("pv-pos", state.positionText || "");
      util.qs("pv-prev").disabled = !state.canPrevious;
      util.qs("pv-next").disabled = !state.canNext;
      const miniBtn = util.qs("pv-mini");
      miniBtn.textContent = state.mini ? "还原" : "小窗";
      miniBtn.title = state.mini ? "退出小窗模式，恢复原来的大小与位置" : "小窗模式：固定到右上角并缩小窗口";
      util.qs("pv-hint").classList.toggle("hidden", !!state.mini);
      util.qs("pv-pin").classList.toggle("hidden", !!state.mini);
      const pinBtn = util.qs("pv-pin");
      pinBtn.title = state.topmost ? "取消置顶" : "切换置顶";
      pinBtn.textContent = state.topmost ? "📌" : "📍";

      const content = state.content;
      if (!content) {
        findBar.close();
        disposeCurrent();
        contentEl.innerHTML = "";
        return;
      }

      const token = `${content.key}:${content.kind}`;
      if (current && current.token === token) return;

      findBar.close();
      disposeCurrent();
      contentEl.innerHTML = "";
      editMode = false;
      pushFocusState(true);

      const def = QL.views[content.kind] || QL.views.info;
      const ctx = {
        token: content.key,
        view: content.kind,
        data: content.data || {},
        reportRendered() {
          bridge.call("preview.rendered", { key: String(content.key), view: content.kind }).catch(() => {});
        },
        reportError(message) {
          bridge.call("preview.renderError", { key: String(content.key), error: String(message) }).catch(() => {});
        },
        setEditMode(flag) {
          editMode = !!flag;
          pushFocusState(true);
        },
        refreshFind() {
          findBar.refresh();
        },
      };
      try {
        const controller = def.mount(contentEl, content.data || {}, ctx) || {};
        current = { controller, token, key: content.key, kind: content.kind };
      } catch (err) {
        console.error(err);
        contentEl.innerHTML = "";
        contentEl.appendChild(el("div", { class: "info-view" },
          el("div", { class: "info-title", text: "渲染失败" }),
          el("div", { class: "info-msg", text: String(err && err.message || err) })));
        ctx.reportError(String(err && err.message || err));
        ctx.reportRendered();
      }
    }

    function isDirty() {
      try {
        return !!(current && current.controller && current.controller.isDirty && current.controller.isDirty());
      } catch (_) {
        return false;
      }
    }
    async function saveCurrent() {
      if (current && current.controller && current.controller.save)
        return !!(await current.controller.save());
      return true;
    }
    async function confirmLeave() {
      if (!isDirty()) return true;
      const choice = await util.showModal({
        title: "未保存的修改",
        message: "当前文件有未保存的修改，是否保存？",
        buttons: [
          { label: "保存", value: "save", primary: true },
          { label: "不保存", value: "discard" },
          { label: "取消", value: "cancel" },
        ],
      });
      if (choice === "cancel" || !choice) return false;
      if (choice === "save") return await saveCurrent();
      return true;
    }

    async function navigate(method) {
      if (!(await confirmLeave())) return;
      bridge.call(method, {}).catch(() => {});
    }

    util.qs("pv-prev").addEventListener("click", () => navigate("preview.previous"));
    util.qs("pv-next").addEventListener("click", () => navigate("preview.next"));
    util.qs("pv-close").addEventListener("click", async () => {
      if (!(await confirmLeave())) return;
      bridge.call("preview.close", {}).catch(() => {});
    });
    util.qs("pv-mini").addEventListener("click", async () => {
      try {
        const res = await bridge.call("preview.toggleMini", {});
        if (res && lastState) {
          lastState.mini = !!res.mini;
          lastState.topmost = !!res.topmost;
          renderChromeOnly();
        }
      } catch (_) { /* ignore */ }
    });
    util.qs("pv-pin").addEventListener("click", async () => {
      try {
        const res = await bridge.call("preview.togglePin", {});
        if (res && lastState) {
          lastState.topmost = !!res.topmost;
          renderChromeOnly();
        }
      } catch (_) { /* ignore */ }
    });

    function renderChromeOnly() {
      if (!lastState) return;
      const miniBtn = util.qs("pv-mini");
      miniBtn.textContent = lastState.mini ? "还原" : "小窗";
      miniBtn.title = lastState.mini ? "退出小窗模式，恢复原来的大小与位置" : "小窗模式：固定到右上角并缩小窗口";
      util.qs("pv-hint").classList.toggle("hidden", !!lastState.mini);
      const pinBtn = util.qs("pv-pin");
      pinBtn.classList.toggle("hidden", !!lastState.mini);
      pinBtn.title = lastState.topmost ? "取消置顶" : "切换置顶";
      pinBtn.textContent = lastState.topmost ? "📌" : "📍";
    }

    util.qs("pv-titlebar").addEventListener("mousedown", ev => {
      if (ev.button !== 0) return;
      if (ev.target.closest("button")) return;
      bridge.call("window.drag", {}).catch(() => {});
    });

    bridge.on("preview.state", renderState);
    bridge.on("theme.changed", data => theme.apply(data && data.dark));

    document.addEventListener("keydown", ev => {
      if ((ev.ctrlKey || ev.metaKey) && !ev.altKey && (ev.key === "f" || ev.key === "F")) {
        if (findBar.open()) {
          ev.preventDefault();
          ev.stopPropagation();
        }
        return;
      }
      if (ev.key === "Escape") {
        if (document.querySelector(".modal-backdrop")) return;
        if (findBar.isOpen()) {
          ev.preventDefault();
          findBar.close();
          return;
        }
        // 播放器全屏时 Esc 先退出全屏，再按一次才关闭预览
        if (document.fullscreenElement) return;
        ev.preventDefault();
        util.qs("pv-close").click();
        return;
      }
      if (ev.key !== "ArrowLeft" && ev.key !== "ArrowRight") return;
      const target = ev.target;
      if (target && (target.tagName === "INPUT" || target.tagName === "TEXTAREA"
        || target.tagName === "SELECT" || target.isContentEditable)) return;
      if (current && current.controller && current.controller.handlesArrows && current.controller.handlesArrows()) return;
      ev.preventDefault();
      navigate(ev.key === "ArrowLeft" ? "preview.previous" : "preview.next");
    });

    bridge.hostCall("probe.setEditorText", p => {
      const ta = document.querySelector("#pv-content .code-input");
      if (!ta) return false;
      ta.value = String(p && p.text != null ? p.text : "");
      ta.dispatchEvent(new Event("input", { bubbles: true }));
      return true;
    });
    bridge.hostCall("probe.isDirty", () => isDirty());
    bridge.hostCall("probe.saveCurrent", async () => await saveCurrent());
    bridge.hostCall("probe.find", p => {
      const query = p && p.query != null ? String(p.query) : "";
      const state = findBar.setQuery(query);
      if (!state) return { open: false, query, total: 0, index: 0 };
      return { open: state.open, query: state.query, total: state.count.total, index: state.count.index };
    });
    bridge.hostCall("probe.findClose", () => { findBar.close(); return true; });

    const state = await bridge.call("ui.ready", {});
    if (state) renderState(state);
  }

  /* ---------------- 启动 ---------------- */
  function boot() {
    const params = new URLSearchParams(location.search);
    const mode = params.get("mode") || "main";
    if (mode === "preview") {
      initPreview().catch(err => console.error(err));
    } else {
      initMain().catch(err => console.error(err));
    }
  }

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot);
  else boot();
})();
