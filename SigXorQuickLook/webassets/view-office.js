/* Office 双引擎预览：结构化（Word 块 / 表格 / 幻灯片）与网页引擎（mammoth / SheetJS / PPTXjs） */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  QL.views.office = {
    mount(container, data, ctx) {
      const canUseWeb = !!data.canUseWeb;
      const structuredAvailable = !!data.structuredAvailable;
      const isWebOnly = !!data.isWebOnly;
      const webKind = data.webKind || "";
      let useWeb = !!data.useWeb && canUseWeb;
      let structured = null;
      let loading = false;
      let unsupported = false;
      let error = "";
      let notice = "";
      let destroyed = false;
      let reported = false;
      let webRendered = false;
      let blobUrl = null;
      let sheetTable = null;

      function reportOnce() {
        if (!reported) { reported = true; ctx.reportRendered(); }
      }

      const btnStructured = el("button", { text: "结构化" });
      const btnWeb = el("button", { text: "网页预览" });
      const seg = el("div", { class: "seg" }, btnStructured, btnWeb);
      const errorEl = el("span", { class: "error" });
      const noticeEl = el("span", { class: "notice" });
      const toolbar = el("div", { class: "tb" }, seg, errorEl, noticeEl);
      const body = el("div", { class: "office-body" });
      const root = el("div", { class: "office-root" }, toolbar, body);
      container.appendChild(root);

      function updateToolbar() {
        btnStructured.classList.toggle("active", !useWeb);
        btnWeb.classList.toggle("active", useWeb);
        btnWeb.disabled = !canUseWeb;
        btnWeb.title = canUseWeb ? "网页渲染引擎" : (data.webBlockReason || "当前文件不支持网页预览");
        errorEl.textContent = error;
        noticeEl.textContent = notice;
      }

      function centerNotice(title, message) {
        body.innerHTML = "";
        body.appendChild(el("div", { class: "office-center" },
          el("div", { class: "info-title", text: title }),
          el("div", { class: "info-msg", text: message || "" })));
      }

      function renderStructured() {
        body.innerHTML = "";
        body.className = "office-body";
        if (!structured) return;
        if (structured.type === "word") {
          const wrap = el("div", { class: "office-word" });
          (structured.blocks || []).forEach(block => {
            const kind = String(block.kind || "").toLowerCase();
            if (kind.startsWith("heading")) {
              const level = Number(kind.replace("heading", "")) || 1;
              const tag = level <= 3 ? "div" : "div";
              wrap.appendChild(el(tag, { class: "w-h" + Math.min(level, 3), text: block.text || "" }));
            } else if (kind === "bullet") {
              wrap.appendChild(el("div", { class: "w-bullet", text: "•  " + (block.text || "") }));
            } else if (kind === "tablerow") {
              const row = el("div", { class: "w-tr" });
              (block.cells || []).forEach(cell => row.appendChild(el("div", { class: "w-td", text: cell })));
              wrap.appendChild(row);
            } else {
              wrap.appendChild(el("div", { class: "w-p", text: block.text || "" }));
            }
          });
          body.appendChild(wrap);
        } else if (structured.type === "sheet") {
          const sheets = structured.sheets || [];
          const tb = el("div", { class: "office-sheet-tb" });
          const picker = el("select", { class: "input" });
          sheets.forEach((sheet, i) => picker.appendChild(el("option", { value: String(i), text: sheet.name })));
          const stats = el("span", {
            class: "stats",
            text: `共 ${sheets.length} 个工作表 · 合计 ${structured.totalRows} 行` + (structured.truncated ? "（已按上限截断显示）" : ""),
          });
          tb.appendChild(el("span", { text: "工作表：" }));
          tb.appendChild(picker);
          tb.appendChild(stats);
          const tableHost = el("div", { style: { flex: "1", minHeight: "0", display: "flex", flexDirection: "column" } });
          body.style.display = "flex";
          body.style.flexDirection = "column";
          body.appendChild(tb);
          body.appendChild(tableHost);

          function showSheet(index) {
            if (sheetTable) { sheetTable.dispose(); sheetTable = null; }
            const sheet = sheets[index];
            if (!sheet) return;
            sheetTable = QL.util.createVirtualTable(tableHost, {
              columns: (sheet.columns || []).map(col => ({ title: col, width: 140 })),
              rowHeight: 24,
              rowCount: (sheet.rows || []).length,
              getRow(i) {
                const row = sheet.rows[i] || [];
                return { cells: row.map(v => v == null ? "" : String(v)) };
              },
            });
          }
          picker.addEventListener("change", () => showSheet(Number(picker.value) || 0));
          if (sheets.length) showSheet(0);
        } else if (structured.type === "slides") {
          const wrap = el("div", { class: "office-slides" });
          (structured.slides || []).forEach(slide => {
            const card = el("div", { class: "office-slide" });
            const head = el("div", { class: "office-slide-head" },
              el("span", { class: "office-slide-badge", text: `第 ${slide.index} 页` }),
              el("span", { class: "office-slide-title", text: slide.title || "" }));
            card.appendChild(head);
            if (slide.renderedImageUrl) {
              card.appendChild(el("img", { class: "office-slide-img", src: slide.renderedImageUrl, alt: "" }));
            } else {
              if (slide.images && slide.images.length) {
                const thumbs = el("div", { class: "office-slide-thumbs" });
                slide.images.forEach(url => thumbs.appendChild(el("img", { src: url, alt: "" })));
                card.appendChild(thumbs);
              }
              if (slide.lines && slide.lines.length) {
                card.appendChild(el("div", { class: "office-slide-lines", text: slide.lines.join("\n") }));
              }
            }
            wrap.appendChild(card);
          });
          body.appendChild(wrap);
        }
      }

      function renderBody() {
        updateToolbar();
        body.style.display = "";
        body.style.flexDirection = "";
        if (sheetTable) { sheetTable.dispose(); sheetTable = null; }
        if (useWeb) {
          renderWeb();
          return;
        }
        if (loading) {
          body.innerHTML = "";
          body.appendChild(el("div", { class: "office-center" },
            el("div", { class: "spinner", style: { marginBottom: "12px" } }),
            el("div", { class: "hint", text: "正在解析文档…" })));
          return;
        }
        if (structured) {
          renderStructured();
          reportOnce();
          return;
        }
        if (unsupported) {
          centerNotice("此格式无结构化视图", notice || error);
          reportOnce();
          return;
        }
        if (error) {
          centerNotice("解析失败", error);
          reportOnce();
          return;
        }
        centerNotice("此格式无结构化视图", notice);
        reportOnce();
      }

      async function loadStructured() {
        if (loading || !structuredAvailable) {
          if (!structuredAvailable) {
            unsupported = true;
            notice = notice || data.webBlockReason || "此格式暂不支持结构化解析。";
            renderBody();
          }
          return;
        }
        loading = true;
        error = "";
        renderBody();
        try {
          const res = await QL.bridge.call("office.loadStructured", {});
          if (destroyed || !res) return;
          loading = false;
          if (res.cancelled) return;
          if (res.notice) notice = res.notice;
          if (res.ok) {
            structured = res.structured;
            error = "";
          } else if (res.unsupported) {
            unsupported = true;
          } else {
            error = res.error || "解析失败";
            if (res.switchToWeb && canUseWeb) {
              useWeb = true;
              renderBody();
              return;
            }
          }
          renderBody();
        } catch (err) {
          if (destroyed) return;
          loading = false;
          error = "解析失败：" + (err && err.message || err);
          renderBody();
        }
      }

      function showWebError(message) {
        error = message;
        updateToolbar();
        if (!isWebOnly && structuredAvailable) {
          notice = "网页引擎失败，已切回结构化预览。";
          useWeb = false;
          updateToolbar();
          loadStructured();
        } else {
          centerNotice("网页预览失败", message);
          reportOnce();
        }
      }

      async function renderWeb() {
        if (webRendered) return;
        webRendered = true;
        updateToolbar();
        body.style.display = "";
        body.style.flexDirection = "";
        body.innerHTML = "";
        body.appendChild(el("div", { class: "office-center" },
          el("div", { class: "spinner", style: { marginBottom: "12px" } }),
          el("div", { class: "hint", text: "正在解析文档…" })));

        const renderer = { docx: renderDocx, xlsx: renderXlsx, xls: renderXlsx, pptx: renderPptx }[webKind];
        if (!renderer) {
          showWebError("不支持的文档类型：" + webKind);
          return;
        }
        try {
          await renderer();
          if (destroyed) return;
          reportOnce();
        } catch (err) {
          if (destroyed) return;
          showWebError(err && err.message ? err.message : String(err));
        }
      }

      async function fetchBytes() {
        const res = await fetch(data.rawUrl, { cache: "no-store" });
        if (!res.ok) throw new Error("拉取文件失败（HTTP " + res.status + "）");
        return res.arrayBuffer();
      }

      async function renderDocx() {
        await QL.util.loadScript("lib/mammoth.browser.min.js");
        const buf = await fetchBytes();
        if (destroyed) return;
        const result = await window.mammoth.convertToHtml({ arrayBuffer: buf });
        if (destroyed) return;
        body.innerHTML = "";
        body.className = "office-body office-web docx";
        body.innerHTML = result.value || "";
      }

      async function renderXlsx() {
        await QL.util.loadScript("lib/xlsx.full.min.js");
        const buf = await fetchBytes();
        if (destroyed) return;
        const wb = window.XLSX.read(new Uint8Array(buf), { type: "array" });
        body.innerHTML = "";
        body.className = "office-body office-web xlsx";
        wb.SheetNames.forEach(name => {
          body.appendChild(el("h4", { text: name }));
          const holder = el("div");
          holder.innerHTML = window.XLSX.utils.sheet_to_html(wb.Sheets[name], { editable: false });
          body.appendChild(holder);
        });
      }

      async function renderPptx() {
        QL.util.loadCss("lib/pptxjs.css");
        await QL.util.loadScript("lib/jquery-1.11.3.min.js");
        await QL.util.loadScript("lib/jszip.min.js");
        await QL.util.loadScript("lib/filereader.js");
        await QL.util.loadScript("lib/pptxjs.min.js");
        if (typeof window.FileReaderJS === "undefined")
          throw new Error("缺少 filereader.js（FileReaderJS），无法渲染 PPTX。");
        if (typeof window.jQuery === "undefined" || typeof window.jQuery.fn.pptxToHtml !== "function")
          throw new Error("PPTXjs 未正确加载。");

        const buf = await fetchBytes();
        if (destroyed) return;
        const blob = new Blob([buf], { type: "application/vnd.openxmlformats-officedocument.presentationml.presentation" });
        blobUrl = URL.createObjectURL(blob);

        body.innerHTML = "";
        body.className = "office-body office-web pptx";
        const holder = el("div", { class: "pptx", id: "pptx-host-" + Date.now() });
        body.appendChild(holder);
        body.appendChild(el("div", { class: "office-center", style: { position: "absolute", inset: "0", background: "var(--surface)" } },
          el("div", { class: "spinner", style: { marginBottom: "12px" } }),
          el("div", { class: "hint", text: "正在渲染幻灯片…" })));

        await new Promise((resolve, reject) => {
          let settled = false;
          const timer = setTimeout(() => {
            if (settled) return;
            settled = true;
            URL.revokeObjectURL(blobUrl);
            blobUrl = null;
            reject(new Error("PPTX 渲染超时，请改用结构化预览。"));
          }, 90000);

          try {
            window.jQuery(holder).pptxToHtml({
              pptxFileUrl: blobUrl,
              slidesScale: 0.7,
              slideMode: false,
              keyBoardShortCut: false,
              mediaProcess: false,
            });
          } catch (err) {
            clearTimeout(timer);
            URL.revokeObjectURL(blobUrl);
            blobUrl = null;
            settled = true;
            reject(err);
            return;
          }

          let tries = 0;
          const poll = setInterval(() => {
            tries++;
            const slides = holder.querySelectorAll(".slide");
            const loadingMsg = holder.querySelector(".slides-loadnig-msg, .slides-loading-msg");
            if (slides.length > 0) {
              clearInterval(poll);
              clearTimeout(timer);
              if (!settled) {
                settled = true;
                URL.revokeObjectURL(blobUrl);
                blobUrl = null;
                const overlay = body.querySelector(".office-center");
                if (overlay) overlay.remove();
                resolve();
              }
              return;
            }
            if (tries > 40 && (!loadingMsg || loadingMsg.style.display === "none") && !holder.innerHTML.trim()) {
              clearInterval(poll);
              clearTimeout(timer);
              if (!settled) {
                settled = true;
                URL.revokeObjectURL(blobUrl);
                blobUrl = null;
                reject(new Error("PPTX 未能渲染出任何幻灯片"));
              }
            }
          }, 250);
        });
      }

      btnStructured.addEventListener("click", () => {
        if (!useWeb) return;
        useWeb = false;
        error = "";
        renderBody();
        if (!structured && structuredAvailable && !loading) loadStructured();
      });
      btnWeb.addEventListener("click", () => {
        if (!canUseWeb) {
          error = data.webBlockReason || "当前文件不支持网页预览。";
          updateToolbar();
          return;
        }
        if (useWeb) return;
        useWeb = true;
        error = "";
        renderBody();
      });

      updateToolbar();
      if (useWeb) {
        renderBody();
      } else if (structuredAvailable) {
        loadStructured();
      } else {
        unsupported = true;
        notice = data.webBlockReason || "此格式暂不支持结构化解析。";
        renderBody();
      }

      return {
        dispose() {
          destroyed = true;
          if (blobUrl) { try { URL.revokeObjectURL(blobUrl); } catch (_) { /* ignore */ } blobUrl = null; }
          if (sheetTable) { sheetTable.dispose(); sheetTable = null; }
        },
      };
    },
  };
})();
