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
  const ICONS = {
    play: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M8 5v14l11-7z" transform="translate(1 0)"/></svg>',
    pause: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M7 5h4v14H7zm6 0h4v14h-4z"/></svg>',
    replay: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 5V1L7 6l5 5V7c3.31 0 6 2.69 6 6s-2.69 6-6 6-6-2.69-6-6H4c0 4.42 3.58 8 8 8s8-3.58 8-8-3.58-8-8-8z"/></svg>',
    volHigh: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M3 9v6h4l5 5V4L7 9H3z"/><path d="M15.5 8.5a5 5 0 010 7M18.5 5.5a9 9 0 010 13" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg>',
    volLow: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M3 9v6h4l5 5V4L7 9H3z"/><path d="M15.5 8.5a5 5 0 010 7" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg>',
    volMute: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M3 9v6h4l5 5V4L7 9H3z"/><path d="M15.5 9.5l5 5m0-5l-5 5" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg>',
    loop: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z"/></svg>',
    full: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z"/></svg>',
    fullExit: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z"/></svg>',
  };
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
      const fileSize = data.sizeText || "";
      // WebView2/Chromium 不能直接解码的内容（HEVC MOV、MKV、AVI、WMV 等）交给后端 ffmpeg 转码
      const requestId = "video-" + ctx.token + "-" + Date.now();
      let dragging = false;
      let chromeHover = false;
      let chromeFocus = false;
      let idleTimer = 0;
      let errorShown = false;
      let transcoding = false;
      let transcoded = false;
      let transcodeFailed = false;
      let disposed = false;

      const video = el("video", { preload: "metadata", playsinline: true });

      const titleEl = el("div", { class: "vp-title", text: data.name || "视频文件" });
      const metaEl = el("div", { class: "vp-meta", text: "正在读取…" });
      const top = el("div", { class: "vp-top" }, titleEl, metaEl);
      const bigPlay = el("button", { class: "vp-bigplay", title: "播放", "aria-label": "播放", html: ICONS.play });

      const played = el("div", { class: "vp-played" });
      const buffered = el("div", { class: "vp-buffered" });
      const thumb = el("div", { class: "vp-thumb" });
      const progress = el("div", { class: "vp-progress", role: "slider", tabindex: "0", title: "进度", "aria-label": "播放进度" },
        el("div", { class: "vp-track" }, buffered, played, thumb));

      const cur = el("span", { class: "vp-time", text: "0:00" });
      const dur = el("span", { class: "vp-time vp-dur", text: "--:--" });
      const btnBack = el("button", { class: "vp-btn vp-seek", title: "后退 5 秒", "aria-label": "后退 5 秒" },
        el("span", { class: "vp-icon", html: ICONS.replay }), el("span", { class: "vp-seek-num", text: "5" }));
      const btnPlay = el("button", { class: "vp-btn vp-play", title: "播放（空格）", "aria-label": "播放", html: ICONS.play });
      const btnFwd = el("button", { class: "vp-btn vp-seek vp-seek-fwd", title: "前进 5 秒", "aria-label": "前进 5 秒" },
        el("span", { class: "vp-icon", html: ICONS.replay }), el("span", { class: "vp-seek-num", text: "5" }));
      const btnMute = el("button", { class: "vp-btn", title: "静音", "aria-label": "静音" });
      const vol = el("input", { type: "range", class: "vp-vol", min: "0", max: "100", value: "100", title: "音量", "aria-label": "音量" });
      const rate = el("select", { class: "vp-rate", title: "倍速", "aria-label": "播放速度" });
      [["0.5", "0.5x"], ["0.75", "0.75x"], ["1", "1x"], ["1.25", "1.25x"], ["1.5", "1.5x"], ["2", "2x"]].forEach(([v, t]) =>
        rate.appendChild(el("option", { value: v, text: t, selected: v === "1" })));
      const btnLoop = el("button", { class: "vp-btn vp-loop", title: "循环播放：关", "aria-label": "循环播放：关", html: ICONS.loop });
      const btnFull = el("button", { class: "vp-btn", title: "全屏", "aria-label": "全屏", html: ICONS.full });

      const controls = el("div", { class: "vp-controls" },
        el("div", { class: "vp-left" },
          btnPlay, btnBack, btnFwd,
          el("div", { class: "vp-times" }, cur, el("span", { class: "vp-sep", text: "/" }), dur)),
        el("div", { class: "vp-spacer" }),
        el("div", { class: "vp-right" }, btnMute, vol, rate, btnLoop, btnFull));
      const bottom = el("div", { class: "vp-bottom" }, progress, controls);
      const chrome = el("div", { class: "vp-chrome" }, top, bigPlay, bottom);

      const statusText = el("span", { text: "" });
      const statusEl = el("div", { class: "video-overlay hidden" }, el("span", { class: "vp-spinner" }), statusText);
      const errorEl = el("div", { class: "media-error vp-error hidden" });
      const root = el("div", { class: "video-root" }, video, chrome, statusEl, errorEl);
      container.appendChild(root);

      function mediaDuration() {
        return isFinite(video.duration) && video.duration > 0 ? video.duration : 0;
      }

      /* ----- 转码（WebView2 不能直接解码时） ----- */
      function showOverlay(text) {
        statusText.textContent = text;
        statusEl.classList.remove("hidden");
        updateBigPlay();
      }
      function hideOverlay() {
        statusEl.classList.add("hidden");
        updateBigPlay();
      }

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
        const duration = mediaDuration();
        QL.bridge.call("video.transcode", { requestId, duration })
          .then(res => {
            if (disposed) return;
            transcoding = false;
            if (!res || !res.ok) {
              if (res && res.cancelled) { hideOverlay(); return; }
              transcodeFailed = true;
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
            reportError("视频转码失败：" + (err && err.message || err));
          });
      }

      /* ----- 控制层自动隐藏 ----- */
      function updateBigPlay() {
        const show = video.paused && !errorShown && !transcoding;
        bigPlay.classList.toggle("visible", show);
      }
      function clearIdle() {
        clearTimeout(idleTimer);
        idleTimer = 0;
        root.classList.remove("idle");
      }
      function canAutoHide() {
        return !video.paused && !dragging && !chromeHover && !chromeFocus && !errorShown && !transcoding;
      }
      function wake() {
        root.classList.remove("idle");
        clearTimeout(idleTimer);
        idleTimer = 0;
        if (canAutoHide()) {
          idleTimer = setTimeout(() => {
            if (canAutoHide()) root.classList.add("idle");
          }, 2600);
        }
      }

      /* ----- 状态刷新 ----- */
      function updatePlayButton() {
        const paused = video.paused;
        btnPlay.innerHTML = paused ? ICONS.play : ICONS.pause;
        btnPlay.title = paused ? "播放（空格）" : "暂停（空格）";
        btnPlay.setAttribute("aria-label", paused ? "播放" : "暂停");
        if (paused) clearIdle(); else wake();
        updateBigPlay();
      }
      function updateMeta() {
        const bits = [];
        if (isFinite(video.duration)) bits.push("时长 " + QL.util.formatTime(video.duration));
        if (fileSize) bits.push("大小 " + fileSize);
        if (video.videoWidth > 0 && video.videoHeight > 0)
          bits.push(video.videoWidth + "×" + video.videoHeight);
        metaEl.textContent = bits.length ? bits.join(" · ") : fileSize;
      }
      function updateVolumeUi() {
        const v = video.muted ? 0 : video.volume;
        btnMute.innerHTML = v <= 0.001 ? ICONS.volMute : v < 0.5 ? ICONS.volLow : ICONS.volHigh;
        btnMute.title = v <= 0.001 ? "取消静音" : "静音";
        btnMute.setAttribute("aria-label", btnMute.title);
        vol.value = String(Math.round(v * 100));
      }
      function updateFullButton() {
        const fs = document.fullscreenElement === root;
        btnFull.innerHTML = fs ? ICONS.fullExit : ICONS.full;
        btnFull.title = fs ? "退出全屏" : "全屏";
        btnFull.setAttribute("aria-label", btnFull.title);
      }
      function reportError(message) {
        errorShown = true;
        transcoding = false;
        hideOverlay();
        errorEl.textContent = message;
        errorEl.classList.remove("hidden");
        metaEl.textContent = fileSize ? "大小 " + fileSize : "";
        btnPlay.disabled = true;
        btnBack.disabled = true;
        btnFwd.disabled = true;
        progress.classList.add("disabled");
        clearIdle();
        updateBigPlay();
      }

      /* ----- 进度条 ----- */
      function setProgressRatio(r) {
        const pct = (Math.max(0, Math.min(1, r)) * 100).toFixed(3) + "%";
        played.style.width = pct;
        thumb.style.left = pct;
      }
      function updateBuffered() {
        const d = mediaDuration();
        let end = 0;
        try {
          for (let i = 0; i < video.buffered.length; i++) end = Math.max(end, video.buffered.end(i));
        } catch (_) { /* ignore */ }
        buffered.style.width = (d > 0 ? Math.min(1, end / d) * 100 : 0).toFixed(3) + "%";
      }
      function ratioAt(ev) {
        const rect = progress.getBoundingClientRect();
        return rect.width > 0 ? Math.max(0, Math.min(1, (ev.clientX - rect.left) / rect.width)) : 0;
      }
      function seekToRatio(r) {
        const d = mediaDuration();
        if (d > 0) video.currentTime = Math.max(0, Math.min(d, r * d));
      }
      function dragTo(ev) {
        const r = ratioAt(ev);
        setProgressRatio(r);
        cur.textContent = QL.util.formatTime(r * mediaDuration());
        seekToRatio(r);
      }
      progress.addEventListener("pointerdown", ev => {
        if (errorShown || mediaDuration() <= 0 || ev.button !== 0) return;
        dragging = true;
        progress.classList.add("dragging");
        try { progress.setPointerCapture(ev.pointerId); } catch (_) { /* ignore */ }
        dragTo(ev);
        wake();
        ev.preventDefault();
      });
      progress.addEventListener("pointermove", ev => { if (dragging) dragTo(ev); });
      function endDrag(ev) {
        if (!dragging) return;
        dragging = false;
        progress.classList.remove("dragging");
        try { progress.releasePointerCapture(ev.pointerId); } catch (_) { /* ignore */ }
        wake();
      }
      progress.addEventListener("pointerup", endDrag);
      progress.addEventListener("pointercancel", endDrag);

      /* ----- 播放器事件 ----- */
      const handlers = {
        loadedmetadata() {
          dur.textContent = QL.util.formatTime(video.duration);
          // 时长可读、音频能放但拿不到画面尺寸：编码不受支持（如 HEVC MOV），转码后再播
          if (!transcoded && !transcoding && !transcodeFailed
            && video.videoWidth === 0 && video.videoHeight === 0
            && isFinite(video.duration) && video.duration > 0) {
            startTranscode();
          }
          updateMeta();
          updateBuffered();
          setProgressRatio(0);
          updateBigPlay();
        },
        progress: updateBuffered,
        durationchange: updateBuffered,
        timeupdate() {
          if (dragging) return;
          const d = mediaDuration();
          if (d > 0) setProgressRatio(video.currentTime / d);
          cur.textContent = QL.util.formatTime(video.currentTime);
        },
        play: updatePlayButton,
        pause: updatePlayButton,
        ended() { if (!video.loop) setProgressRatio(0); },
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

      function togglePlay() {
        if (video.paused) video.play().catch(() => {});
        else video.pause();
      }
      btnPlay.addEventListener("click", togglePlay);
      bigPlay.addEventListener("click", togglePlay);
      video.addEventListener("click", togglePlay);
      btnBack.addEventListener("click", () => { video.currentTime = Math.max(0, video.currentTime - 5); });
      btnFwd.addEventListener("click", () => {
        const d = mediaDuration();
        if (d > 0) video.currentTime = Math.min(d, video.currentTime + 5);
      });
      btnMute.addEventListener("click", () => {
        if (video.muted || video.volume <= 0.001) {
          video.muted = false;
          if (video.volume <= 0.001) video.volume = 1;
        } else {
          video.muted = true;
        }
      });
      vol.addEventListener("input", () => {
        const v = Math.max(0, Math.min(1, Number(vol.value) / 100));
        video.volume = v;
        video.muted = v <= 0.001;
      });
      video.addEventListener("volumechange", updateVolumeUi);
      rate.addEventListener("change", () => { video.playbackRate = parseFloat(rate.value) || 1; });
      btnLoop.addEventListener("click", () => {
        video.loop = !video.loop;
        btnLoop.classList.toggle("active", video.loop);
        btnLoop.title = video.loop ? "循环播放：开" : "循环播放：关";
        btnLoop.setAttribute("aria-label", btnLoop.title);
      });
      btnFull.addEventListener("click", () => {
        if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
        else if (root.requestFullscreen) root.requestFullscreen().catch(() => {});
        wake();
      });
      document.addEventListener("fullscreenchange", updateFullButton);

      root.addEventListener("mousemove", wake);
      root.addEventListener("pointerdown", wake);
      bottom.addEventListener("pointerenter", () => { chromeHover = true; wake(); });
      bottom.addEventListener("pointerleave", () => { chromeHover = false; wake(); });
      function syncChromeFocus() {
        const a = document.activeElement;
        let visible = false;
        try { visible = !!(a && bottom.contains(a) && a.matches(":focus-visible")); } catch (_) { /* ignore */ }
        chromeFocus = visible;
        wake();
      }
      bottom.addEventListener("focusin", () => setTimeout(syncChromeFocus, 0));
      bottom.addEventListener("focusout", () => setTimeout(syncChromeFocus, 0));

      function onKeyDown(ev) {
        if (ev.target && (ev.target.tagName === "INPUT" || ev.target.tagName === "SELECT")) return;
        if (ev.code === "Space") { ev.preventDefault(); ev.stopPropagation(); togglePlay(); wake(); }
      }
      document.addEventListener("keydown", onKeyDown);

      updateVolumeUi();
      updatePlayButton();
      updateFullButton();
      video.src = data.src;
      ctx.reportRendered();

      return {
        dispose() {
          disposed = true;
          clearTimeout(idleTimer);
          transcodeCallbacks.delete(requestId);
          document.removeEventListener("keydown", onKeyDown);
          document.removeEventListener("fullscreenchange", updateFullButton);
          if (document.fullscreenElement === root) document.exitFullscreen().catch(() => {});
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
