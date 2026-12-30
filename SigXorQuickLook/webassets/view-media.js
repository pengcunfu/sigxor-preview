/* 图片、音频、视频、PDF、SVG、字体预览视图 */
(function () {
  "use strict";
  const QL = (window.QL = window.QL || {});
  const el = QL.util.el;

  /* ---------------- 图片 ---------------- */
  QL.views.image = {
    mount(container, data, ctx) {
      let naturalW = 0, naturalH = 0;
      let fit = true, zoom = 1;
      const infoEl = el("span", { class: "status", text: data.sizeText || "" });
      const zoomLabel = el("span", { class: "status", text: "适应窗口" });
      const btnFit = el("button", { class: "btn", text: "适应窗口" });
      const btnActual = el("button", { class: "btn", text: "实际大小" });
      const btnIn = el("button", { class: "btn", text: "放大" });
      const btnOut = el("button", { class: "btn", text: "缩小" });
      const toolbar = el("div", { class: "tb" },
        btnFit, btnActual, btnIn, btnOut,
        el("span", { class: "sep" }), infoEl, zoomLabel,
        el("span", { class: "spacer" }),
        el("span", { class: "status", text: "滚轮上下 · Shift+滚轮左右 · Ctrl+滚轮缩放" }));

      const img = el("img", { src: data.src, alt: data.name || "" });
      const canvas = el("div", { class: "img-canvas fit" }, img);
      const stage = el("div", { class: "img-stage", tabindex: "0" }, canvas);
      const root = el("div", { class: "img-root" }, toolbar, stage);
      container.appendChild(root);

      function applyLayout() {
        if (fit) {
          canvas.className = "img-canvas fit";
          img.style.width = "";
          img.style.height = "";
          zoomLabel.textContent = "适应窗口";
        } else {
          canvas.className = "img-canvas zoomed";
          if (naturalW > 0) {
            img.style.width = Math.max(1, Math.round(naturalW * zoom)) + "px";
            img.style.height = "auto";
          }
          zoomLabel.textContent = Math.round(zoom * 100) + "%";
        }
      }

      function fitZoom() {
        if (!naturalW || !naturalH) return 1;
        const vw = stage.clientWidth || 1;
        const vh = stage.clientHeight || 1;
        return Math.min(vw / naturalW, vh / naturalH);
      }

      function zoomAt(factor, mouseX, mouseY) {
        const oldZoom = fit ? fitZoom() : zoom;
        const newZoom = Math.max(0.05, Math.min(16, Math.round(oldZoom * factor * 1000) / 1000));
        const imgX = (mouseX + stage.scrollLeft) / oldZoom;
        const imgY = (mouseY + stage.scrollTop) / oldZoom;
        zoom = newZoom;
        fit = false;
        applyLayout();
        stage.scrollLeft = Math.max(0, imgX * newZoom - mouseX);
        stage.scrollTop = Math.max(0, imgY * newZoom - mouseY);
      }

      function centerZoom(factor) {
        zoomAt(factor, (stage.clientWidth || 0) / 2, (stage.clientHeight || 0) / 2);
      }

      function onWheel(ev) {
        if (ev.ctrlKey) {
          ev.preventDefault();
          const rect = stage.getBoundingClientRect();
          zoomAt(ev.deltaY < 0 ? 1.25 : 1 / 1.25, ev.clientX - rect.left, ev.clientY - rect.top);
          return;
        }
        if (ev.shiftKey) {
          ev.preventDefault();
          stage.scrollLeft -= ev.deltaY;
        }
      }

      function onKeyDown(ev) {
        let handled = true;
        if (ev.ctrlKey) {
          if (ev.key === "+" || ev.key === "=") centerZoom(1.25);
          else if (ev.key === "-" || ev.key === "_") centerZoom(1 / 1.25);
          else if (ev.key === "0") { zoom = 1; fit = false; applyLayout(); }
          else handled = false;
        } else {
          const step = 48;
          if (ev.key === "ArrowLeft") stage.scrollLeft -= step;
          else if (ev.key === "ArrowRight") stage.scrollLeft += step;
          else if (ev.key === "ArrowUp") stage.scrollTop -= step;
          else if (ev.key === "ArrowDown") stage.scrollTop += step;
          else handled = false;
        }
        if (handled) { ev.preventDefault(); ev.stopPropagation(); }
      }

      function onResize() { if (fit) applyLayout(); }

      img.addEventListener("load", () => {
        naturalW = img.naturalWidth;
        naturalH = img.naturalHeight;
        infoEl.textContent = `${naturalW} × ${naturalH} · ${data.sizeText || ""}`;
        applyLayout();
        ctx.reportRendered();
      });
      img.addEventListener("error", () => {
        infoEl.textContent = "图片加载失败";
        ctx.reportRendered();
      });
      btnFit.addEventListener("click", () => { fit = true; applyLayout(); stage.scrollLeft = 0; stage.scrollTop = 0; });
      btnActual.addEventListener("click", () => { zoom = 1; fit = false; applyLayout(); });
      btnIn.addEventListener("click", () => centerZoom(1.25));
      btnOut.addEventListener("click", () => centerZoom(1 / 1.25));
      stage.addEventListener("wheel", onWheel, { passive: false });
      stage.addEventListener("keydown", onKeyDown);
      window.addEventListener("resize", onResize);

      applyLayout();
      stage.focus();

      return {
        handlesArrows: () => true,
        dispose() {
          window.removeEventListener("resize", onResize);
          stage.removeEventListener("wheel", onWheel);
          stage.removeEventListener("keydown", onKeyDown);
        },
      };
    },
  };

  /* ---------------- 音频 ---------------- */
  function buildRange() {
    return el("input", { type: "range", min: "0", max: "1000", value: "0", step: "1", disabled: true });
  }

  QL.views.audio = {
    mount(container, data, ctx) {
      const nameEl = el("div", { class: "media-name", text: data.name || "音频文件" });
      const metaEl = el("div", { class: "media-meta", text: "正在读取…" });
      const seek = buildRange();
      const cur = el("span", { text: "0:00" });
      const dur = el("span", { text: "--:--" });
      const btnBack = el("button", { class: "btn", text: "⏪ 5s", title: "后退 5 秒" });
      const btnPlay = el("button", { class: "btn play", text: "▶", title: "播放 / 暂停" });
      const btnFwd = el("button", { class: "btn", text: "5s ⏩", title: "前进 5 秒" });
      const vol = el("input", { type: "range", min: "0", max: "100", value: "100" });
      const rate = el("select", { class: "input", title: "倍速" });
      [["0.75", "0.75x"], ["1", "1x"], ["1.25", "1.25x"], ["1.5", "1.5x"], ["2", "2x"]].forEach(([v, t], i) =>
        rate.appendChild(el("option", { value: v, text: t, selected: i === 1 })));
      const btnLoop = el("button", { class: "btn", text: "循环: 关", title: "循环播放" });
      const errorEl = el("div", { class: "media-error hidden" });
      const audio = el("audio", { preload: "metadata" });

      const card = el("div", { class: "media-card" },
        el("div", { class: "media-glyph", text: "♪" }),
        nameEl, metaEl, seek,
        el("div", { class: "media-times" }, cur, dur),
        el("div", { class: "media-controls" }, btnBack, btnPlay, btnFwd),
        el("div", { class: "media-row" }, el("span", { text: "音量" }), vol, rate, btnLoop),
        errorEl);
      const root = el("div", { class: "media-stage" }, card, audio);
      container.appendChild(root);

      const fileName = data.name || "音频文件";
      const fileSize = data.sizeText || "";
      let seeking = false;

      function fmt(t) { return QL.util.formatTime(t); }
      function updatePlayButton() {
        btnPlay.textContent = audio.paused ? "▶" : "❚❚";
        btnPlay.title = audio.paused ? "播放" : "暂停";
      }
      function updateMeta() {
        const bits = [fileName];
        if (isFinite(audio.duration)) bits.push("时长 " + fmt(audio.duration));
        if (fileSize) bits.push("大小 " + fileSize);
        if (isFinite(audio.duration) && audio.duration > 0 && fileSize) {
          const m = /^([\d.]+)\s*(B|KB|MB|GB)$/.exec(fileSize);
          if (m) {
            const mult = { B: 1, KB: 1024, MB: 1024 * 1024, GB: 1024 * 1024 * 1024 }[m[2]];
            const kbps = Math.round(parseFloat(m[1]) * mult * 8 / audio.duration / 1000);
            if (kbps > 0) bits.push("约 " + kbps + " kbps");
          }
        }
        metaEl.textContent = bits.join(" · ");
      }
      function reportError(message) {
        errorEl.classList.remove("hidden");
        errorEl.textContent = message;
        metaEl.textContent = fileSize ? "大小 " + fileSize : "";
        btnPlay.disabled = true;
        seek.disabled = true;
      }

      const handlers = {
        loadedmetadata() {
          seek.disabled = false;
          dur.textContent = fmt(audio.duration);
          updateMeta();
        },
        timeupdate() {
          if (!seeking && isFinite(audio.duration) && audio.duration > 0)
            seek.value = String(Math.round(audio.currentTime / audio.duration * 1000));
          cur.textContent = fmt(audio.currentTime);
        },
        play: updatePlayButton,
        pause: updatePlayButton,
        ended() { seek.value = "0"; },
        error() {
          const code = audio.error ? audio.error.code : 0;
          if (code === 2) reportError("音频数据读取失败（网络/拦截错误）。");
          else if (code === 3) reportError("音频解码失败，文件可能已损坏。");
          else if (code === 4) reportError("无法播放此音频（编码不受支持，或媒体流未正确返回）。常见不支持：WMA / AIFF / MIDI。");
          else reportError("音频播放失败（错误码 " + code + "）。");
        },
      };
      Object.keys(handlers).forEach(k => audio.addEventListener(k, handlers[k]));

      seek.addEventListener("input", () => { seeking = true; });
      seek.addEventListener("change", () => {
        if (isFinite(audio.duration) && audio.duration > 0)
          audio.currentTime = Number(seek.value) / 1000 * audio.duration;
        seeking = false;
      });
      btnPlay.addEventListener("click", () => { if (audio.paused) audio.play(); else audio.pause(); });
      btnBack.addEventListener("click", () => { audio.currentTime = Math.max(0, audio.currentTime - 5); });
      btnFwd.addEventListener("click", () => {
        if (isFinite(audio.duration)) audio.currentTime = Math.min(audio.duration, audio.currentTime + 5);
      });
      vol.addEventListener("input", () => { audio.volume = Number(vol.value) / 100; });
      rate.addEventListener("change", () => { audio.playbackRate = parseFloat(rate.value); });
      btnLoop.addEventListener("click", () => {
        audio.loop = !audio.loop;
        btnLoop.textContent = "循环: " + (audio.loop ? "开" : "关");
      });
      function onKeyDown(ev) {
        if (ev.target && (ev.target.tagName === "INPUT" || ev.target.tagName === "SELECT")) return;
        if (ev.code === "Space") { ev.preventDefault(); ev.stopPropagation(); btnPlay.click(); }
      }
      document.addEventListener("keydown", onKeyDown);

      updatePlayButton();
      audio.src = data.src;
      ctx.reportRendered();

      return {
        dispose() {
          document.removeEventListener("keydown", onKeyDown);
          try { audio.pause(); audio.src = ""; } catch (_) { /* ignore */ }
        },
      };
    },
  };

  /* ---------------- 视频 ---------------- */
  // 后端转码进度：按请求 id 分发（bridge.on 不支持取消订阅，统一挂一次监听）
  const transcodeCallbacks = new Map();
  let transcodeHookInstalled = false;
  function ensureTranscodeHook() {
    if (transcodeHookInstalled) return;
    transcodeHookInstalled = true;
    QL.bridge.on("video.transcodeProgress", p => {
      if (!p) return;
      const handler = transcodeCallbacks.get(p.requestId);
      if (handler) handler(p.percent);
    });
  }

  QL.views.video = {
    mount(container, data, ctx) {
      const video = el("video", { preload: "metadata", playsinline: true });
      const statusEl = el("div", { class: "video-overlay hidden" });
      const viewport = el("div", { class: "video-viewport" }, video, statusEl);

      const nameEl = el("div", { class: "media-name", text: data.name || "视频文件" });
      const metaEl = el("div", { class: "media-meta", text: "正在读取…" });
      const seek = buildRange();
      const cur = el("span", { text: "0:00" });
      const dur = el("span", { text: "--:--" });
      const btnBack = el("button", { class: "btn", text: "-5s", title: "后退 5 秒" });
      const btnPlay = el("button", { class: "btn play", text: "▶", title: "播放 / 暂停" });
      const btnFwd = el("button", { class: "btn", text: "+5s", title: "前进 5 秒" });
      const vol = el("input", { type: "range", min: "0", max: "100", value: "100" });
      const rate = el("select", { title: "倍速" });
      [["0.75", "0.75x"], ["1", "1x"], ["1.25", "1.25x"], ["1.5", "1.5x"], ["2", "2x"]].forEach(([v, t], i) =>
        rate.appendChild(el("option", { value: v, text: t, selected: i === 1 })));
      const btnLoop = el("button", { class: "btn", text: "循环: 关", title: "循环播放" });
      const errorEl = el("div", { class: "media-error hidden" });

      const bar = el("div", { class: "video-bar" },
        nameEl, metaEl, seek,
        el("div", { class: "media-times" }, cur, dur),
        el("div", { class: "media-controls" }, btnBack, btnPlay, btnFwd),
        el("div", { class: "media-row" }, el("span", { text: "音量" }), el("span", { class: "grow" }, vol), rate, btnLoop),
        errorEl);
      const root = el("div", { class: "video-root" }, viewport, bar);
      container.appendChild(root);

      const fileSize = data.sizeText || "";
      let seeking = false;
      // WebView2/Chromium 不能直接解码的内容（HEVC MOV、MKV、AVI、WMV 等）交给后端 ffmpeg 转码
      const requestId = "video-" + ctx.token + "-" + Date.now();
      let transcoding = false;
      let transcoded = false;
      let transcodeFailed = false;
      let disposed = false;

      function showOverlay(text) {
        statusEl.textContent = text;
        statusEl.classList.remove("hidden");
      }
      function hideOverlay() { statusEl.classList.add("hidden"); }

      ensureTranscodeHook();
      transcodeCallbacks.set(requestId, percent => {
        if (disposed || !transcoding) return;
        const pct = Math.max(0, Math.min(100, Math.round(Number(percent) || 0)));
        showOverlay("正在转码视频以便预览… " + pct + "%");
      });

      function startTranscode() {
        if (transcoding || transcoded || transcodeFailed || disposed) return;
        transcoding = true;
        showOverlay("正在转码视频以便预览…");
        const duration = isFinite(video.duration) && video.duration > 0 ? video.duration : 0;
        QL.bridge.call("video.transcode", { requestId, duration })
          .then(res => {
            if (disposed) return;
            transcoding = false;
            if (!res || !res.ok) {
              if (res && res.cancelled) return;
              transcodeFailed = true;
              hideOverlay();
              reportError((res && res.error ? res.error : "视频转码失败。")
                + " 可尝试安装系统「HEVC 视频扩展」，或用外部播放器打开。");
              return;
            }
            transcoded = true;
            hideOverlay();
            const wasPlaying = !video.paused;
            const resumeTime = video.currentTime || 0;
            video.src = res.src;
            video.load();
            let restored = false;
            const restore = () => {
              if (restored || disposed) return;
              restored = true;
              try {
                if (resumeTime > 0 && isFinite(video.duration) && resumeTime < video.duration)
                  video.currentTime = resumeTime;
              } catch (_) { /* ignore */ }
              if (wasPlaying) video.play().catch(() => {});
            };
            video.addEventListener("loadedmetadata", restore, { once: true });
          })
          .catch(err => {
            if (disposed) return;
            transcoding = false;
            transcodeFailed = true;
            hideOverlay();
            reportError("视频转码失败：" + (err && err.message || err));
          });
      }

      function updatePlayButton() {
        btnPlay.textContent = video.paused ? "▶" : "❚❚";
        btnPlay.title = video.paused ? "播放" : "暂停";
      }
      function updateMeta() {
        const bits = [];
        if (isFinite(video.duration)) bits.push("时长 " + QL.util.formatTime(video.duration));
        if (fileSize) bits.push("大小 " + fileSize);
        if (video.videoWidth > 0 && video.videoHeight > 0)
          bits.push(video.videoWidth + "×" + video.videoHeight);
        metaEl.textContent = bits.length ? bits.join(" · ") : fileSize;
      }
      function reportError(message) {
        hideOverlay();
        errorEl.classList.remove("hidden");
        errorEl.textContent = message;
        metaEl.textContent = fileSize ? "大小 " + fileSize : "";
        btnPlay.disabled = true;
        seek.disabled = true;
      }

      const handlers = {
        loadedmetadata() {
          seek.disabled = false;
          dur.textContent = QL.util.formatTime(video.duration);
          // 时长可读、音频能放但拿不到画面尺寸：编码不受支持（如 HEVC MOV），转码后再播
          if (!transcoded && !transcoding && !transcodeFailed
            && video.videoWidth === 0 && video.videoHeight === 0
            && isFinite(video.duration) && video.duration > 0) {
            startTranscode();
          }
          updateMeta();
        },
        timeupdate() {
          if (!seeking && isFinite(video.duration) && video.duration > 0)
            seek.value = String(Math.round(video.currentTime / video.duration * 1000));
          cur.textContent = QL.util.formatTime(video.currentTime);
        },
        play: updatePlayButton,
        pause: updatePlayButton,
        ended() { if (!video.loop) seek.value = "0"; },
        error() {
          // 转码失败已有更具体的提示，不再用原始媒体错误覆盖
          if (transcodeFailed) return;
          // 正在转码时忽略原始文件的临时错误，以转码结果为准
          if (transcoding) return;
          // 容器或编码不受支持（MKV、AVI、WMV、部分 MOV 等）时浏览器直接报错，同样先尝试转码
          if (!transcoded) {
            startTranscode();
            return;
          }
          const code = video.error ? video.error.code : 0;
          if (code === 2) reportError("视频数据读取失败（网络/拦截错误）。");
          else if (code === 3) reportError("视频解码失败，文件可能已损坏。");
          else if (code === 4) reportError("无法播放此视频（编码不受支持）。");
          else reportError("视频播放失败（错误码 " + code + "）。");
        },
      };
      Object.keys(handlers).forEach(k => video.addEventListener(k, handlers[k]));

      seek.addEventListener("input", () => { seeking = true; });
      seek.addEventListener("change", () => {
        if (isFinite(video.duration) && video.duration > 0)
          video.currentTime = Number(seek.value) / 1000 * video.duration;
        seeking = false;
      });
      btnPlay.addEventListener("click", () => { if (video.paused) video.play(); else video.pause(); });
      btnBack.addEventListener("click", () => { video.currentTime = Math.max(0, video.currentTime - 5); });
      btnFwd.addEventListener("click", () => {
        if (isFinite(video.duration)) video.currentTime = Math.min(video.duration, video.currentTime + 5);
      });
      vol.addEventListener("input", () => { video.volume = Number(vol.value) / 100; });
      rate.addEventListener("change", () => { video.playbackRate = parseFloat(rate.value); });
      btnLoop.addEventListener("click", () => {
        video.loop = !video.loop;
        btnLoop.textContent = "循环: " + (video.loop ? "开" : "关");
      });
      video.addEventListener("click", () => { if (video.paused) video.play(); else video.pause(); });
      function onKeyDown(ev) {
        if (ev.target && (ev.target.tagName === "INPUT" || ev.target.tagName === "SELECT")) return;
        if (ev.code === "Space") { ev.preventDefault(); ev.stopPropagation(); btnPlay.click(); }
      }
      document.addEventListener("keydown", onKeyDown);

      updatePlayButton();
      video.src = data.src;
      ctx.reportRendered();

      return {
        dispose() {
          disposed = true;
          transcodeCallbacks.delete(requestId);
          document.removeEventListener("keydown", onKeyDown);
          try { video.pause(); video.src = ""; } catch (_) { /* ignore */ }
        },
      };
    },
  };

  /* ---------------- PDF ---------------- */
  QL.views.pdf = {
    mount(container, data, ctx) {
      const frame = el("iframe", { class: "frame-pane", src: data.src, title: data.name || "PDF" });
      container.appendChild(frame);
      ctx.reportRendered();
      return {
        dispose() { frame.src = "about:blank"; },
      };
    },
  };

  /* ---------------- SVG ---------------- */
  QL.views.svg = {
    mount(container, data, ctx) {
      const img = el("img", { src: data.src, alt: data.name || "SVG" });
      const stage = el("div", { class: "svg-stage" }, img);
      container.appendChild(stage);
      img.addEventListener("load", () => ctx.reportRendered());
      img.addEventListener("error", () => {
        stage.innerHTML = '<div class="info-view"><div class="info-title">SVG 加载失败</div><div class="info-msg">无法显示该矢量图。</div></div>';
        ctx.reportRendered();
      });
      ctx.reportRendered();
      return {};
    },
  };

  /* ---------------- 字体 ---------------- */
  QL.views.font = {
    mount(container, data, ctx) {
      const family = "QLFont-" + ctx.token;
      let formatHint = "";
      if (data.format) formatHint = ` format("${data.format}")`;
      const style = el("style", {
        text: `@font-face { font-family: "${family}"; src: url("${data.fontUrl}")${formatHint}; font-display: swap; }`,
      });
      document.head.appendChild(style);

      const inner = el("div", { class: "font-inner" });
      inner.appendChild(el("div", { class: "font-summary", text: data.summary || "" }));
      if (data.versionText)
        inner.appendChild(el("div", { class: "font-version", text: data.versionText }));
      if (data.error)
        inner.appendChild(el("div", { class: "font-error", text: data.error }));

      if (data.canPreview) {
        const addSample = (label, text, size, lineHeight) => {
          inner.appendChild(el("div", { class: "font-section-label", text: label }));
          inner.appendChild(el("div", {
            class: "font-sample",
            text,
            style: {
              fontFamily: `"${family}", sans-serif`,
              fontSize: size + "px",
              lineHeight: lineHeight || 1.35,
            },
          }));
        };
        addSample("拉丁字母", "ABCDEFGHIJKLMNOPQRSTUVWXYZ\nabcdefghijklmnopqrstuvwxyz\n0123456789", 28, 36);
        addSample("中文样本", "天地玄黄 宇宙洪荒\n永和九年 兰亭序\n汉体预览 字体测试", 28, 40);
        addSample("符号", "!@#$%^&*()_+-=[]{}|;:',.<>?/", 24);
        inner.appendChild(el("div", { class: "font-section-label", text: "字号阶梯" }));
        [12, 18, 24, 36, 48].forEach(size => {
          inner.appendChild(el("div", {
            class: "font-sample",
            text: "汉体 Aa " + size,
            style: { fontFamily: `"${family}", sans-serif`, fontSize: size + "px", marginBottom: "4px" },
          }));
        });
      }

      const pane = el("div", { class: "font-pane" }, inner);
      container.appendChild(pane);
      ctx.reportRendered();

      return {
        dispose() { style.remove(); },
      };
    },
  };
})();
