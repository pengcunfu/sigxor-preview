/* 页面内查找：DOM 文本高亮（mark）与预览窗查找条 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  const DEFAULT_IGNORE = "script,style,noscript,textarea,input,select,option,button,.find-bar,.md-outline,.tb";

  /**
   * 在容器内做大小写不敏感的文本查找，命中用 <mark class="ql-find-hit"> 包裹。
   * options: { ignore: CSS 选择器, onScroll(mark): 自定义滚动到命中位置 }
   * 返回 { setQuery, next, prev, refresh, clear, state, query }
   */
  QL.createDomSearch = function (container, options) {
    options = options || {};
    const ignore = options.ignore || DEFAULT_IGNORE;
    const maxMatches = 5000;
    let marks = [];
    let current = -1;
    let query = "";

    function clearMarks() {
      if (!marks.length) return;
      const parents = new Set();
      for (const mark of marks) {
        const parent = mark.parentNode;
        if (!parent) continue;
        parent.replaceChild(document.createTextNode(mark.textContent || ""), mark);
        parents.add(parent);
      }
      parents.forEach(p => { try { p.normalize(); } catch (_) { /* ignore */ } });
      marks = [];
      current = -1;
    }

    function skipped(node) {
      const parent = node.parentElement;
      if (!parent) return true;
      if (parent.closest(ignore)) return true;
      return false;
    }

    function build() {
      clearMarks();
      if (!query || !container) return;
      const lower = query.toLowerCase();
      const walker = document.createTreeWalker(container, NodeFilter.SHOW_TEXT, {
        acceptNode(node) {
          if (!node.nodeValue || !node.nodeValue.trim()) return NodeFilter.FILTER_REJECT;
          if (skipped(node)) return NodeFilter.FILTER_REJECT;
          return NodeFilter.FILTER_ACCEPT;
        },
      });
      const nodes = [];
      let n;
      while ((n = walker.nextNode())) nodes.push(n);

      for (const node of nodes) {
        if (marks.length >= maxMatches) break;
        const text = node.nodeValue;
        const hay = text.toLowerCase();
        let from = 0;
        let last = 0;
        let idx;
        let frag = null;
        while ((idx = hay.indexOf(lower, from)) !== -1) {
          if (!frag) frag = document.createDocumentFragment();
          if (idx > last) frag.appendChild(document.createTextNode(text.slice(last, idx)));
          const mark = document.createElement("mark");
          mark.className = "ql-find-hit";
          mark.textContent = text.slice(idx, idx + query.length);
          frag.appendChild(mark);
          marks.push(mark);
          last = idx + query.length;
          from = last;
          if (marks.length >= maxMatches) break;
        }
        if (frag) {
          if (last < text.length) frag.appendChild(document.createTextNode(text.slice(last)));
          node.parentNode.replaceChild(frag, node);
        }
      }
    }

    function scrollTo(mark) {
      if (options.onScroll) { options.onScroll(mark); return; }
      if (mark.scrollIntoView) mark.scrollIntoView({ block: "center", inline: "nearest" });
    }

    function select(index) {
      if (!marks.length) { current = -1; return; }
      if (current >= 0 && marks[current]) marks[current].classList.remove("ql-find-current");
      current = ((index % marks.length) + marks.length) % marks.length;
      const mark = marks[current];
      mark.classList.add("ql-find-current");
      scrollTo(mark);
    }

    function state() {
      return { total: marks.length, index: marks.length ? current + 1 : 0 };
    }

    return {
      setQuery(q) {
        query = String(q == null ? "" : q);
        build();
        if (marks.length) select(0);
        return state();
      },
      next() {
        if (marks.length) select(current + 1);
        return state();
      },
      prev() {
        if (marks.length) select(current - 1);
        return state();
      },
      refresh() {
        if (!query) return state();
        const prevIndex = current;
        build();
        if (marks.length) select(Math.min(Math.max(prevIndex, 0), marks.length - 1));
        return state();
      },
      clear() {
        clearMarks();
        query = "";
        return state();
      },
      state,
      get query() { return query; },
    };
  };

  /**
   * 查找条：挂在宿主元素内（绝对定位），由预览窗统一管理。
   * options: { getSearch() -> search | null, onOpen?, onClose? }
   * 返回 { bar, open, close, refresh, isOpen, setQuery, state }
   */
  QL.createFindBar = function (host, options) {
    options = options || {};
    const input = el("input", {
      class: "input find-input",
      type: "text",
      placeholder: "在页面中查找",
      spellcheck: "false",
      autocomplete: "off",
    });
    const countEl = el("span", { class: "find-count" });
    const btnPrev = el("button", { class: "find-btn", title: "上一个 (Shift+Enter)", text: "↑" });
    const btnNext = el("button", { class: "find-btn", title: "下一个 (Enter)", text: "↓" });
    const btnClose = el("button", { class: "find-btn", title: "关闭 (Esc)", text: "✕" });
    const bar = el("div", { class: "find-bar hidden" }, input, countEl, btnPrev, btnNext, btnClose);
    host.appendChild(bar);

    let activeSearch = null;
    let open = false;
    let timer = 0;

    function renderState(st) {
      const total = st ? st.total : 0;
      const index = st ? st.index : 0;
      if (!input.value) {
        countEl.textContent = "";
        countEl.classList.remove("empty");
      } else if (!total) {
        countEl.textContent = "无结果";
        countEl.classList.add("empty");
      } else {
        countEl.textContent = index + "/" + total;
        countEl.classList.remove("empty");
      }
      btnPrev.disabled = !total;
      btnNext.disabled = !total;
    }

    function currentSearch() {
      return options.getSearch ? options.getSearch() : null;
    }

    function runQuery() {
      const search = currentSearch();
      if (activeSearch && activeSearch !== search) activeSearch.clear();
      activeSearch = search;
      const q = input.value;
      if (!search || !q) {
        if (search) search.clear();
        activeSearch = search;
        renderState(null);
        return;
      }
      renderState(search.setQuery(q));
    }

    function step(forward) {
      const search = currentSearch();
      if (!search || !input.value) return;
      if (search !== activeSearch) { runQuery(); return; }
      renderState(forward ? search.next() : search.prev());
    }

    function openBar() {
      const search = currentSearch();
      if (!search) return false;
      if (!open) {
        open = true;
        bar.classList.remove("hidden");
        if (options.onOpen) options.onOpen();
      }
      input.focus();
      input.select();
      clearTimeout(timer);
      if (input.value) runQuery();
      else renderState(null);
      return true;
    }

    function close() {
      if (!open) return;
      open = false;
      clearTimeout(timer);
      bar.classList.add("hidden");
      if (activeSearch) { activeSearch.clear(); activeSearch = null; }
      renderState(null);
      if (options.onClose) options.onClose();
    }

    function refresh() {
      if (!open) return null;
      clearTimeout(timer);
      runQuery();
      return state();
    }

    function state() {
      return {
        open,
        query: input.value,
        count: activeSearch ? activeSearch.state() : { total: 0, index: 0 },
      };
    }

    input.addEventListener("input", () => {
      clearTimeout(timer);
      timer = setTimeout(runQuery, 60);
    });
    input.addEventListener("keydown", ev => {
      if (ev.key === "Enter") {
        ev.preventDefault();
        ev.stopPropagation();
        clearTimeout(timer);
        step(!ev.shiftKey);
      } else if (ev.key === "Escape") {
        ev.preventDefault();
        ev.stopPropagation();
        close();
      } else if (ev.key === "ArrowLeft" || ev.key === "ArrowRight") {
        ev.stopPropagation();
      }
    });
    // 按钮不抢输入框焦点，避免焦点离开输入框后空格 / Esc 被当成预览热键
    [btnPrev, btnNext].forEach(btn => btn.addEventListener("mousedown", ev => ev.preventDefault()));
    btnNext.addEventListener("click", () => step(true));
    btnPrev.addEventListener("click", () => step(false));
    btnClose.addEventListener("click", () => close());

    return {
      bar,
      open: openBar,
      close,
      refresh,
      isOpen: () => open,
      setQuery(q) {
        if (!open && !openBar()) return null;
        input.value = String(q == null ? "" : q);
        clearTimeout(timer);
        runQuery();
        return state();
      },
      state,
    };
  };
})();
