(() => {
  "use strict";

  const state = {
    config: null,
    wallpapers: [],
    rgbCatalog: [],
    fonts: [],
    weather: [],
    filter: "all",
    search: "",
    cpuHistory: [],
    gpuHistory: [],
    clockDragUnlocked: true,
    onlineMode: "all",
    onlineResults: [],
    latestUpdateInfo: null
  };

  const ZONE_LABELS = {
    fans: "Fans do Gabinete / AIO",
    ram: "Memórias RAM RGB",
    motherboard: "Placa-Mãe & VRM",
    gpu: "Placa de Vídeo (GPU)",
    strips: "Fitas LED / ARGB"
  };

  const $ = (id) => document.getElementById(id);

  function post(action, data = {}) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action, data });
    }
  }

  let toastTimer = null;
  function showToast(msg) {
    const el = $("toast");
    el.textContent = msg;
    el.classList.remove("hidden");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add("hidden"), 3400);
  }

  // Navigation (with legacy "desktop" alias -> "widgets")
  function switchTab(tabId) {
    const resolved = tabId === "desktop" ? "widgets" : tabId;
    document.querySelectorAll(".nav-btn").forEach((b) => {
      b.classList.toggle("active", b.dataset.tab === resolved);
    });
    document.querySelectorAll(".tab-panel").forEach((p) => {
      p.classList.toggle("active", p.id === `tab-${resolved}`);
    });
    const mainEl = document.querySelector(".content");
    if (mainEl) mainEl.scrollTop = 0;
  }

  function switchWidgetSubtab(subId) {
    document.querySelectorAll("#widgetsSubtabs .subtab-btn").forEach((b) => {
      b.classList.toggle("active", b.dataset.subtab === subId);
    });
    document.querySelectorAll("#tab-widgets .subtab-panel").forEach((p) => {
      p.classList.toggle("active", p.id === subId);
    });
  }

  document.querySelectorAll(".nav-btn").forEach((btn) => {
    btn.addEventListener("click", () => switchTab(btn.dataset.tab));
  });
  document.querySelectorAll("#widgetsSubtabs .subtab-btn").forEach((btn) => {
    btn.addEventListener("click", () => switchWidgetSubtab(btn.dataset.subtab));
  });
  document.querySelectorAll("[data-jump-tab]").forEach((btn) => {
    btn.addEventListener("click", () => switchTab(btn.dataset.jumpTab));
  });

  // Incoming messages from C# host
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", (ev) => {
      const msg = ev.data;
      if (!msg || !msg.type) return;

      if (msg.type === "init") {
        state.config = msg.payload.config;
        state.wallpapers = msg.payload.wallpapers || [];
        state.rgbCatalog = msg.payload.rgbCatalog || [];
        state.fonts = msg.payload.fonts || [];
        state.weather = msg.payload.weather || [];
        populateFontSelects();
        syncUiFromConfig();
        renderWallpapers();
        renderRgbCatalog();
        renderZones();
        renderWeather(state.weather);
        renderHomeDashboard();
        renderDesktopPreview();
        if (msg.payload.hardware) renderHardware(msg.payload.hardware);
        if (msg.payload.rgbFrame) renderRgbFrame(msg.payload.rgbFrame);
        if (msg.payload.gameMode) updateGameModeBadge(msg.payload.gameMode);
        if (msg.payload.latestUpdate) renderUpdateResult(msg.payload.latestUpdate);
        if (msg.payload.taskbarStatus) renderTaskbarStatus(msg.payload.taskbarStatus);
        if (msg.payload.windowsTheme) renderWindowsThemeState(msg.payload.windowsTheme);
        if (msg.payload.notesSyncStatus) renderNotesSyncStatus(msg.payload.notesSyncStatus);
        if (msg.payload.gamdiasStatus) renderGamdiasStatus(msg.payload.gamdiasStatus);
      } else if (msg.type === "state") {
        state.config = msg.payload.config;
        state.wallpapers = msg.payload.wallpapers || [];
        if (msg.payload.fonts) {
          state.fonts = msg.payload.fonts;
          populateFontSelects();
        }
        syncUiFromConfig();
        if (msg.payload.windowsTheme) renderWindowsThemeState(msg.payload.windowsTheme);
        renderWallpapers();
        renderZones();
        renderWeather(state.weather);
        renderHomeDashboard();
        renderDesktopPreview();
      } else if (msg.type === "hardware") {
        renderHardware(msg.payload);
      } else if (msg.type === "weather") {
        state.weather = msg.payload || [];
        renderWeather(state.weather);
      } else if (msg.type === "weatherSearch") {
        renderWeatherSearchResults(msg.payload || []);
      } else if (msg.type === "onlineWallpapers") {
        state.onlineResults = msg.payload || [];
        renderOnlineWallpapers();
      } else if (msg.type === "updateChecking") {
        $("updateStatusBox").textContent = msg.payload?.message || "Verificando atualizações no GitHub...";
        showToast("Verificando atualizações do Visual Lume...");
      } else if (msg.type === "updateResult") {
        renderUpdateResult(msg.payload);
      } else if (msg.type === "updateProgress") {
        const pct = msg.payload.percent || 0;
        const stage = msg.payload.stageText || `Baixando atualização oficial do GitHub: ${pct}%...`;
        $("updateProgressWrap").classList.remove("hidden");
        $("updateProgressBar").style.width = `${pct}%`;
        $("updateStatusBox").textContent = stage;
        $("updateBannerProgressWrap").classList.remove("hidden");
        $("updateBannerProgressBar").style.width = `${pct}%`;
        $("updateBannerStatus").classList.remove("hidden");
        $("updateBannerStatus").textContent = stage;
        $("btnBannerUpdateNow").disabled = true;
        $("btnDownloadUpdate").disabled = true;
      } else if (msg.type === "updateDownloadDone") {
        $("updateStatusBox").textContent = msg.payload.message;
        $("updateBannerStatus").classList.remove("hidden");
        $("updateBannerStatus").textContent = msg.payload.message;
        $("btnBannerUpdateNow").disabled = !!msg.payload.ok;
        $("btnDownloadUpdate").disabled = !!msg.payload.ok;
      } else if (msg.type === "rgbFrame") {
        renderRgbFrame(msg.payload);
      } else if (msg.type === "gameMode") {
        updateGameModeBadge(msg.payload);
      } else if (msg.type === "taskbarStatus") {
        renderTaskbarStatus(msg.payload);
      } else if (msg.type === "shelfSelected") {
        if (msg.payload?.id) {
          state.selectedShelfId = msg.payload.id;
          if (state.config) renderShelvesUi(state.config);
        }
      } else if (msg.type === "noteSelected") {
        if (msg.payload?.id) {
          state.selectedNoteId = msg.payload.id;
          if (state.config) renderNotesUi(state.config);
        }
      } else if (msg.type === "notesSyncStatus") {
        renderNotesSyncStatus(msg.payload);
      } else if (msg.type === "gamdiasStatus") {
        renderGamdiasStatus(msg.payload);
      } else if (msg.type === "switchTab") {
        switchTab(msg.payload.tab);
      } else if (msg.type === "toast") {
        showToast(msg.payload.message);
      }
    });
  }

  function populateFontSelects() {
    ["selClockDayFont", "selClockDateFont"].forEach((id) => {
      const sel = $(id);
      if (!sel) return;
      const prev = sel.value;
      sel.replaceChildren();
      state.fonts.forEach((f) => {
        const opt = document.createElement("option");
        opt.value = f;
        opt.textContent = f;
        sel.appendChild(opt);
      });
      if (prev) sel.value = prev;
    });
  }

  function updateGameModeBadge(gm) {
    const side = $("sideGameBadge");
    const badge = $("gameModeStatusBadge");
    const homePill = $("homeGameModePill");
    if (!gm) return;
    if (gm.hibernated) {
      side.textContent = `⏸ Hibernado (${gm.gameName || "Jogo"})`;
      side.classList.add("hibernated");
      badge.textContent = `Hibernado — Jogo detectado: ${gm.gameName || "Ativo"}`;
      badge.className = "badge badge-amber";
      if (homePill) {
        homePill.textContent = `⏸ Hibernado (${gm.gameName || "Jogo"})`;
        homePill.className = "badge badge-amber";
      }
    } else {
      side.textContent = "● 100% Local • Zero Telemetria";
      side.classList.remove("hibernated");
      const en = state.config?.gameModeEnabled;
      badge.textContent = en ? "Ativo — Monitorando execução de jogos" : "Desativado pelo usuário";
      badge.className = en ? "badge badge-lume" : "badge badge-muted";
      if (homePill) {
        homePill.textContent = en ? "● Modo Jogo: Ativo" : "○ Modo Jogo: Desativado";
        homePill.className = en ? "badge badge-lume" : "badge badge-muted";
      }
    }
  }

  function syncUiFromConfig() {
    const c = state.config;
    if (!c) return;

    $("folderPathText").textContent = c.wallpaperFolder || "Nenhuma pasta selecionada ainda";
    $("chkSubfolders").checked = !!c.includeSubfolders;
    $("selVideoFit").value = c.videoFit || "cover";
    $("rngSpeed").value = c.videoSpeed ?? 1.0;
    $("lblSpeed").textContent = `${Number(c.videoSpeed ?? 1.0).toFixed(2)}x`;
    $("rngVolume").value = c.videoVolume ?? 0;
    $("lblVolume").textContent = `${Math.round((c.videoVolume ?? 0) * 100)}%`;
    $("rngBright").value = c.wallpaperBrightness ?? 1.0;
    $("lblBright").textContent = `${Math.round((c.wallpaperBrightness ?? 1.0) * 100)}%`;
    $("rngSat").value = c.wallpaperSaturation ?? 1.0;
    $("lblSat").textContent = `${Math.round((c.wallpaperSaturation ?? 1.0) * 100)}%`;
    $("rngBlur").value = c.wallpaperBlur ?? 0;
    $("lblBlur").textContent = `${Math.round(c.wallpaperBlur ?? 0)}px`;
    $("chkVideoMuted").checked = !!c.videoMuted;
    $("chkPauseFs").checked = !!c.pauseVideoOnFullscreen;
    $("chkSyncLock").checked = !!c.syncLockScreen;
    $("chkSlideshow").checked = !!c.slideshowEnabled;
    $("numSlideMin").value = c.slideshowIntervalMinutes ?? 15;

    const badge = $("activeWpBadge");
    if (c.activeWallpaperType === "video") {
      badge.textContent = "Vídeo .MP4 Ativo";
      badge.className = "badge badge-pink";
    } else if (c.activeWallpaperType === "image") {
      badge.textContent = "Imagem Ativa";
      badge.className = "badge badge-lume";
    } else {
      badge.textContent = "Original do Windows";
      badge.className = "badge badge-muted";
    }

    // Weather
    $("chkWeatherEnabled").checked = !!c.weatherEnabled;
    $("chkDesktopWeather").checked = !!c.desktopWeatherEnabled;
    $("chkDesktopWeatherQuick").checked = !!c.desktopWeatherEnabled;
    const wOp = c.desktopWeatherOpacity ?? 0.78;
    const wWid = c.desktopWeatherWidth ?? 305;
    const wScl = c.desktopWeatherScale ?? 1.0;
    $("rngWeatherOp").value = wOp;
    $("lblWeatherOp").textContent = `${Math.round(wOp * 100)}%`;
    $("rngWeatherOpQuick").value = wOp;
    $("lblWeatherOpQuick").textContent = `${Math.round(wOp * 100)}%`;
    $("rngWeatherWidth").value = wWid;
    $("lblWeatherWidth").textContent = `${Math.round(wWid)}px`;
    $("rngWeatherWidthQuick").value = wWid;
    $("lblWeatherWidthQuick").textContent = `${Math.round(wWid)}px`;
    $("rngWeatherScale").value = wScl;
    $("lblWeatherScale").textContent = `${Number(wScl).toFixed(2)}x`;
    $("rngWeatherScaleQuick").value = wScl;
    $("lblWeatherScaleQuick").textContent = `${Number(wScl).toFixed(2)}x`;
    $("chkWeatherLocked").checked = !!c.desktopWeatherLocked;
    const locCount = (c.weatherLocations || []).length;
    $("weatherCountBadge").textContent = `${locCount} / 3 locais`;

    // Desktop Clock
    const clk = c.desktopClock;
    if (clk) {
      $("chkDesktopClock").checked = !!clk.enabled;
      $("selClockDayFont").value = clk.dayFont || "Anurati (Mond)";
      $("selClockDateFont").value = clk.dateFont || "Quicksand (Mond)";
      $("selClockPos").value = clk.positionPreset || "center";
      $("rngClockScale").value = clk.scale ?? 1.25;
      $("lblClockScale").textContent = `${Number(clk.scale ?? 1.25).toFixed(2)}x`;
      $("rngClockSpace").value = clk.letterSpacing ?? 2;
      $("lblClockSpace").textContent = `${clk.letterSpacing ?? 2}`;
      $("rngClockOpacity").value = clk.opacity ?? 0.95;
      $("lblClockOpacity").textContent = `${Math.round((clk.opacity ?? 0.95) * 100)}%`;
      $("colClockText").value = clk.textColor || "#FFFFFF";
      $("chkClockShowDay").checked = clk.showDay !== false;
      $("chkClockShowDate").checked = clk.showDate !== false;
      $("chkClockShowTime").checked = clk.showTime !== false;
      $("chkClockShowSec").checked = !!clk.showSeconds;
      state.clockDragUnlocked = !clk.locked;
      $("btnClockDragMode").textContent = state.clockDragUnlocked
        ? "✥ Arraste Livre Ativo (Clique para Travar)"
        : "🔒 Relógio Travado (Clique para Destravar)";
    }

    // Game Mode & Desktop toggles
    $("chkGameMode").checked = !!c.gameModeEnabled;
    $("selGameAction").value = c.gameModeAction || "hibernate";
    $("inpCustomGames").value = (c.customGameProcesses || []).join(", ");

    $("chkTopBar").checked = !!c.topBarEnabled;
    $("chkTopBarCrystal").checked = c.topBarCrystalGlass !== false;

    // Crystal Dock & Mac Animations
    const dk = c.dock || {};
    $("chkDock").checked = !!(dk.enabled ?? c.dockEnabled);
    $("selDockDisplayMode").value = dk.displayMode || "floating";
    $("chkDockExpandHover").checked = dk.expandOnHover !== false;
    $("rngDockTbOffset").value = dk.taskbarOffsetPx ?? 12;
    $("lblDockTbOffset").textContent = `${dk.taskbarOffsetPx ?? 12}px`;
    updateDockModeControlsVisibility();
    $("selDockStyle").value = dk.glassStyle || "crystal";
    $("colDockTint").value = dk.glassTintHex || "#8CFF1A";
    $("rngDockOpacity").value = dk.glassOpacity ?? 0.38;
    $("lblDockOpacity").textContent = `${Math.round((dk.glassOpacity ?? 0.38) * 100)}%`;
    $("rngDockIconSize").value = dk.iconSize ?? 46;
    $("lblDockIconSize").textContent = `${dk.iconSize ?? 46}px`;
    $("rngDockMagScale").value = dk.magnificationScale ?? 1.55;
    $("lblDockMagScale").textContent = `${Number(dk.magnificationScale ?? 1.55).toFixed(2)}x`;
    $("rngDockMagRange").value = dk.magnificationRange ?? 135;
    $("lblDockMagRange").textContent = `${Math.round(dk.magnificationRange ?? 135)}px`;
    $("rngDockMagLift").value = dk.magnificationLift ?? 14;
    $("lblDockMagLift").textContent = `${Math.round(dk.magnificationLift ?? 14)}px`;
    $("chkDockMag").checked = dk.macMagnificationEnabled !== false;
    $("chkDockBounce").checked = dk.macBounceEnabled !== false;
    $("chkDockShimmer").checked = dk.crystalShimmerEnabled !== false;
    $("chkDockWinPins").checked = dk.showWindowsTaskbarPins !== false;
    $("chkDockRunning").checked = dk.showRunningApps !== false;
    $("chkDockPinned").checked = dk.showPinnedShortcuts !== false;
    $("chkDockAutoHide").checked = !!dk.autoHide;

    // Native Windows Taskbar 100% Transparent / Crystal Glass
    const ntb = c.nativeTaskbar || {};
    $("chkNativeTaskbarCrystal").checked = !!ntb.crystalEnabled;
    $("selNativeTbMode").value = ntb.mode || "clear";
    $("colNativeTbTint").value = ntb.tintHex || "#0A1018";
    const tbOp = ntb.opacity ?? 0;
    $("rngNativeTbOp").value = tbOp;
    $("lblNativeTbOp").textContent = `${Math.round(tbOp * 100)}%`;
    $("chkNativeTbHideBorder").checked = ntb.hideTopBorder !== false;
    $("chkNativeTbOpaqueMax").checked = !!ntb.opaqueOnMaximized;
    syncNativeTbModePills(ntb.mode || "clear");

    // Transparent File Explorer (0% - 100% opacity)
    const exp = c.explorerGlass || {};
    $("chkExplorerGlass").checked = !!exp.enabled;
    const expOp = exp.opacityPercent ?? 85;
    $("rngExplorerOp").value = expOp;
    $("lblExplorerOp").textContent = `${expOp}%`;
    $("chkExplorerAcrylic").checked = exp.enableAcrylicBackdrop !== false;
    updateExplorerPreview();

    $("chkHud").checked = !!c.desktopHudEnabled;
    $("selHudPos").value = c.hudPosition || "top-right";
    $("rngHudOp").value = c.hudOpacity ?? 0.84;
    $("lblHudOp").textContent = `${Math.round((c.hudOpacity ?? 0.84) * 100)}%`;
    $("chkHudStorage").checked = c.hudShowStorage !== false;
    $("chkHudLocked").checked = !!c.hudLocked;

    // Desktop Folders / Shelves (Games, Work, Tools, etc.)
    renderShelvesUi(c);

    // Desktop Sticky Notes + Cloud Sync
    renderNotesUi(c);

    // GAMDIAS Digital Display
    const gd = c.gamdiasDisplay || {};
    if ($("chkGamdiasEnabled")) $("chkGamdiasEnabled").checked = gd.enabled !== false;
    if ($("selGamdiasSensor")) $("selGamdiasSensor").value = gd.sensorSource || "cpu";
    const gdAlarm = gd.alarmTempC ?? 90;
    if ($("rngGamdiasAlarm")) $("rngGamdiasAlarm").value = gdAlarm;
    if ($("lblGamdiasAlarm")) $("lblGamdiasAlarm").textContent = `${gdAlarm} °C`;
    if ($("chkGamdiasKeepGameMode")) $("chkGamdiasKeepGameMode").checked = gd.keepActiveInGameMode !== false;

    $("chkSpotlight").checked = !!c.spotlightHotkeyEnabled;
    $("chkControlCenterHotkey").checked = c.controlCenterHotkeyEnabled !== false;
    $("chkStartMenuHotkey").checked = c.startMenuHotkeyEnabled !== false;
    $("chkStartup").checked = !!c.startWithWindows;
    $("chkTray").checked = !!c.minimizeToTray;

    // Hot Corners
    const hc = c.hotCorners || {};
    $("chkHotCorners").checked = !!hc.enabled;
    $("selHcTL").value = hc.topLeft || "task_view";
    $("selHcTR").value = hc.topRight || "notifications";
    $("selHcBL").value = hc.bottomLeft || "show_desktop";
    $("selHcBR").value = hc.bottomRight || "control_center";
    $("rngHcDwell").value = hc.dwellMs ?? 280;
    $("lblHcDwell").textContent = `${hc.dwellMs ?? 280}ms`;

    // Start Menu
    const sm = c.startMenu || {};
    $("rngSmBlur").value = sm.blurRadius ?? 22;
    $("lblSmBlur").textContent = `${Math.round(sm.blurRadius ?? 22)}px`;
    $("rngSmDarken").value = Math.round((sm.darkenAmount ?? 0.48) * 100);
    $("lblSmDarken").textContent = `${Math.round((sm.darkenAmount ?? 0.48) * 100)}%`;
    $("rngSmVeil").value = Math.round((sm.veilAmount ?? 0.10) * 100);
    $("lblSmVeil").textContent = `${Math.round((sm.veilAmount ?? 0.10) * 100)}%`;
    $("rngSmIcon").value = sm.iconSize ?? 64;
    $("lblSmIcon").textContent = `${sm.iconSize ?? 64}px`;
    $("colSmTint").value = sm.tintColor || "#0A1422";

    // Updates
    const up = c.updates || {};
    $("inpUpdateRepo").value = up.releasesRepo || "Pegazuswarri0R/visual-lume";
    $("chkUpdateAutoNotify").checked = up.autoNotify !== false;

    // RGB controls
    const r = c.rgb;
    if (r) {
      $("chkRgbPower").checked = !!r.enabled;
      $("colRgb1").value = r.primaryColor || "#8CFF1A";
      $("colRgb2").value = r.secondaryColor || "#00F0FF";
      $("colRgb3").value = r.tertiaryColor || "#8B5CF6";
      $("rngRgbBright").value = r.brightness ?? 0.9;
      $("lblRgbBright").textContent = `${Math.round((r.brightness ?? 0.9) * 100)}%`;
      $("rngRgbSpeed").value = r.speed ?? 1.0;
      $("lblRgbSpeed").textContent = `${Number(r.speed ?? 1.0).toFixed(1)}x`;
      $("chkRgbReverse").checked = !!r.reverseDirection;
      $("inpOrgbHost").value = r.openRgbHost || "127.0.0.1";
      $("inpOrgbPort").value = r.openRgbPort || 6742;
      $("chkAutoOrgb").checked = !!r.autoConnectOpenRgb;
      $("chkGigaHid").checked = !!r.enableGigabyteHid;
      renderProfiles(r.savedProfiles || []);
      highlightActiveEffect(r.globalEffectId);
    }
  }

  // Render Wallpapers Gallery using guaranteed Shell Thumbnails + Hover MP4 Playback
  function renderWallpapers() {
    const grid = $("wallpaperGrid");
    const empty = $("wallpaperEmpty");
    grid.replaceChildren();

    const q = state.search.trim().toLowerCase();
    const list = state.wallpapers.filter((item) => {
      if (state.filter !== "all" && item.type !== state.filter) return false;
      if (q && !item.name.toLowerCase().includes(q)) return false;
      return true;
    });

    if (list.length === 0) {
      empty.classList.remove("hidden");
      return;
    }
    empty.classList.add("hidden");

    const activePath = (state.config?.activeWallpaperPath || "").toLowerCase();

    list.forEach((item) => {
      const card = document.createElement("div");
      card.className = "wp-card";
      if (item.fullPath.toLowerCase() === activePath) card.classList.add("active");

      const wrap = document.createElement("div");
      wrap.className = "wp-thumb-wrap";

      // Always render crisp instant Shell thumbnail (works for MP4, MKV, JPG, PNG, WebP without Admin!)
      const thumbImg = document.createElement("img");
      thumbImg.src = item.thumbUrl || item.url;
      thumbImg.alt = item.name;
      thumbImg.loading = "lazy";
      wrap.appendChild(thumbImg);

      if (item.type === "video") {
        let hoverVid = null;
        card.addEventListener("mouseenter", () => {
          if (!hoverVid) {
            hoverVid = document.createElement("video");
            hoverVid.className = "wp-hover-vid";
            hoverVid.src = item.url;
            hoverVid.muted = true;
            hoverVid.loop = true;
            hoverVid.playsInline = true;
            wrap.appendChild(hoverVid);
          }
          hoverVid.play().then(() => hoverVid.classList.add("playing")).catch(() => {});
        });
        card.addEventListener("mouseleave", () => {
          if (hoverVid) {
            hoverVid.classList.remove("playing");
            hoverVid.pause();
            hoverVid.currentTime = 0;
          }
        });
      }

      const pill = document.createElement("span");
      pill.className = item.type === "video" ? "wp-type-pill video" : "wp-type-pill";
      pill.textContent = item.type === "video" ? `▶ ${item.extension}` : item.extension;
      wrap.appendChild(pill);

      const meta = document.createElement("div");
      meta.className = "wp-meta";
      const nameEl = document.createElement("span");
      nameEl.className = "wp-name";
      nameEl.textContent = item.name;
      nameEl.title = item.relativePath;
      const sizeEl = document.createElement("span");
      sizeEl.className = "wp-size";
      sizeEl.textContent = item.sizeFormatted;
      meta.append(nameEl, sizeEl);

      card.append(wrap, meta);
      card.addEventListener("click", () => post("wallpaper:apply", { path: item.fullPath }));
      grid.appendChild(card);
    });
  }

  // Wallpaper Source View Switcher (Local Folder vs Online Search Engine)
  $("btnWpViewLocal").addEventListener("click", () => {
    $("btnWpViewLocal").classList.add("active");
    $("btnWpViewOnline").classList.remove("active");
    $("wpLocalPanel").classList.remove("hidden");
    $("wpOnlinePanel").classList.add("hidden");
  });
  $("btnWpViewOnline").addEventListener("click", () => {
    $("btnWpViewOnline").classList.add("active");
    $("btnWpViewLocal").classList.remove("active");
    $("wpOnlinePanel").classList.remove("hidden");
    $("wpLocalPanel").classList.add("hidden");
    if (state.onlineResults.length === 0) triggerOnlineSearch();
  });

  document.querySelectorAll("#onlineModeGroup .seg-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      document.querySelectorAll("#onlineModeGroup .seg-btn").forEach((b) => b.classList.remove("active"));
      btn.classList.add("active");
      state.onlineMode = btn.dataset.mode;
      triggerOnlineSearch();
    });
  });

  function triggerOnlineSearch() {
    const q = $("inpOnlineSearch").value.trim() || "cyberpunk";
    const modeLabel = state.onlineMode === "motionbgs"
      ? "MotionBGs 4K/HD .MP4"
      : state.onlineMode === "video"
        ? "Vídeos .MP4 (MotionBGs + Mixkit)"
        : state.onlineMode === "image"
          ? "Estáticos 4K (Wallhaven)"
          : "MotionBGs .MP4 + Wallhaven 4K + Mixkit";
    $("onlineStatusText").textContent = `Buscando wallpapers "${q}" (${modeLabel})...`;
    $("onlineGrid").replaceChildren();
    post("wallpaper:searchOnline", { query: q, mode: state.onlineMode });
  }

  $("btnOnlineSearch").addEventListener("click", triggerOnlineSearch);
  $("inpOnlineSearch").addEventListener("keydown", (e) => { if (e.key === "Enter") triggerOnlineSearch(); });
  document.querySelectorAll("#onlineQuickTags .tag-chip").forEach((chip) => {
    chip.addEventListener("click", () => {
      $("inpOnlineSearch").value = chip.dataset.q;
      triggerOnlineSearch();
    });
  });

  function renderOnlineWallpapers() {
    const grid = $("onlineGrid");
    grid.replaceChildren();
    const list = state.onlineResults || [];
    $("onlineCountBadge").textContent = `${list.length} resultados`;
    $("onlineStatusText").textContent = list.length
      ? "Passe o mouse nos vídeos .MP4 para ver a prévia em movimento. Clique em Salvar ou Aplicar Agora."
      : "Nenhum resultado encontrado para este termo. Tente palavras como cyberpunk, neon, space, rain ou nature.";

    list.forEach((item) => {
      const card = document.createElement("div");
      card.className = "wp-card";

      const wrap = document.createElement("div");
      wrap.className = "wp-thumb-wrap";

      const img = document.createElement("img");
      img.src = item.thumbUrl;
      img.alt = item.title;
      img.loading = "lazy";
      wrap.appendChild(img);

      if (item.type === "video" && item.previewUrl) {
        let hv = null;
        card.addEventListener("mouseenter", () => {
          if (!hv) {
            hv = document.createElement("video");
            hv.className = "wp-hover-vid";
            hv.src = item.previewUrl;
            hv.muted = true;
            hv.loop = true;
            hv.playsInline = true;
            wrap.appendChild(hv);
          }
          hv.play().then(() => hv.classList.add("playing")).catch(() => {});
        });
        card.addEventListener("mouseleave", () => {
          if (hv) { hv.classList.remove("playing"); hv.pause(); }
        });
      }

      const pill = document.createElement("span");
      pill.className = item.type === "video" ? "wp-type-pill video" : "wp-type-pill";
      pill.textContent = item.type === "video" ? `▶ ${item.resolution}` : item.resolution;
      wrap.appendChild(pill);

      const meta = document.createElement("div");
      meta.className = "wp-meta";
      const nm = document.createElement("span");
      nm.className = "wp-name";
      nm.textContent = item.title;
      const src = document.createElement("span");
      src.className = "wp-size";
      src.textContent = item.source;
      meta.append(nm, src);

      const actions = document.createElement("div");
      actions.className = "wp-online-actions";
      const btnSave = document.createElement("button");
      btnSave.className = "btn btn-ghost";
      btnSave.textContent = "⬇ Salvar";
      btnSave.addEventListener("click", (e) => {
        e.stopPropagation();
        post("wallpaper:downloadOnline", { item, apply: false });
      });
      const btnApply = document.createElement("button");
      btnApply.className = "btn btn-primary";
      btnApply.textContent = "✦ Aplicar";
      btnApply.addEventListener("click", (e) => {
        e.stopPropagation();
        post("wallpaper:downloadOnline", { item, apply: true });
      });
      actions.append(btnSave, btnApply);

      card.append(wrap, meta, actions);
      grid.appendChild(card);
    });
  }

  // Wallpaper Event Listeners
  $("btnPickFolder").addEventListener("click", () => post("wallpaper:pickFolder"));
  $("btnPickFolderEmpty").addEventListener("click", () => post("wallpaper:pickFolder"));
  $("btnRescanFolder").addEventListener("click", () => post("wallpaper:rescan"));
  $("btnOpenFolder").addEventListener("click", () => post("wallpaper:openFolder"));
  $("btnRestoreWallpaper").addEventListener("click", () => post("wallpaper:restoreOriginal"));
  $("btnStopVideo").addEventListener("click", () => post("wallpaper:stopVideo"));

  document.querySelectorAll("#wpFilterGroup .seg-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      document.querySelectorAll("#wpFilterGroup .seg-btn").forEach((b) => b.classList.remove("active"));
      btn.classList.add("active");
      state.filter = btn.dataset.filter;
      renderWallpapers();
    });
  });

  $("wpSearch").addEventListener("input", (e) => {
    state.search = e.target.value;
    renderWallpapers();
  });

  function emitWallpaperOptions() {
    post("wallpaper:updateOptions", {
      includeSubfolders: $("chkSubfolders").checked,
      videoFit: $("selVideoFit").value,
      videoSpeed: parseFloat($("rngSpeed").value),
      videoVolume: parseFloat($("rngVolume").value),
      wallpaperBrightness: parseFloat($("rngBright").value),
      wallpaperSaturation: parseFloat($("rngSat").value),
      wallpaperBlur: parseFloat($("rngBlur").value),
      videoMuted: $("chkVideoMuted").checked,
      pauseVideoOnFullscreen: $("chkPauseFs").checked,
      syncLockScreen: $("chkSyncLock").checked,
      slideshowEnabled: $("chkSlideshow").checked,
      slideshowIntervalMinutes: parseInt($("numSlideMin").value, 10) || 15
    });
  }

  ["chkSubfolders", "selVideoFit", "chkVideoMuted", "chkPauseFs", "chkSyncLock", "chkSlideshow", "numSlideMin"].forEach((id) => {
    $(id).addEventListener("change", emitWallpaperOptions);
  });
  ["rngSpeed", "rngVolume", "rngBright", "rngSat", "rngBlur"].forEach((id) => {
    $(id).addEventListener("input", () => {
      $("lblSpeed").textContent = `${parseFloat($("rngSpeed").value).toFixed(2)}x`;
      $("lblVolume").textContent = `${Math.round(parseFloat($("rngVolume").value) * 100)}%`;
      $("lblBright").textContent = `${Math.round(parseFloat($("rngBright").value) * 100)}%`;
      $("lblSat").textContent = `${Math.round(parseFloat($("rngSat").value) * 100)}%`;
      $("lblBlur").textContent = `${Math.round(parseFloat($("rngBlur").value))}px`;
      emitWallpaperOptions();
    });
  });

  // Weather UI (up to 3 locations)
  $("chkWeatherEnabled").addEventListener("change", () => {
    post("weather:toggle", { enabled: $("chkWeatherEnabled").checked });
  });
  $("chkDesktopWeatherQuick").addEventListener("change", () => {
    $("chkDesktopWeather").checked = $("chkDesktopWeatherQuick").checked;
    emitShellConfig();
  });
  $("btnWeatherRefresh").addEventListener("click", () => post("weather:refresh"));
  $("btnWeatherSearch").addEventListener("click", () => {
    const q = $("inpWeatherSearch").value.trim();
    if (q.length < 2) return showToast("Digite pelo menos 2 letras da cidade.");
    post("weather:search", { query: q });
  });
  $("inpWeatherSearch").addEventListener("keydown", (e) => {
    if (e.key === "Enter") $("btnWeatherSearch").click();
  });

  function renderWeatherSearchResults(results) {
    const box = $("weatherSearchResults");
    box.replaceChildren();
    if (!results.length) {
      box.classList.remove("hidden");
      const m = document.createElement("span");
      m.className = "muted";
      m.textContent = "Nenhuma cidade encontrada.";
      box.appendChild(m);
      return;
    }
    box.classList.remove("hidden");
    results.forEach((city) => {
      const btn = document.createElement("button");
      btn.className = "weather-pick-btn";
      const label = [city.name, city.region, city.country].filter(Boolean).join(", ");
      btn.textContent = `+ ${label}`;
      btn.addEventListener("click", () => {
        post("weather:addLocation", city);
        box.classList.add("hidden");
        $("inpWeatherSearch").value = "";
      });
      box.appendChild(btn);
    });
  }

  function renderWeather(readings) {
    const grid = $("weatherCards");
    grid.replaceChildren();
    const locs = state.config?.weatherLocations || [];
    $("weatherCountBadge").textContent = `${locs.length} / 3 locais`;

    if (locs.length === 0) {
      const m = document.createElement("div");
      m.className = "muted";
      m.textContent = "Nenhum local adicionado. Busque uma cidade acima para monitorar o tempo de até 3 locais.";
      grid.appendChild(m);
      return;
    }

    locs.forEach((loc) => {
      const r = (readings || []).find((x) => x.id === loc.id);
      const card = document.createElement("div");
      card.className = "weather-card";

      const head = document.createElement("div");
      head.className = "weather-card-head";
      const info = document.createElement("div");
      const cityEl = document.createElement("div");
      cityEl.className = "weather-city";
      cityEl.textContent = loc.name;
      const regEl = document.createElement("div");
      regEl.className = "weather-region";
      regEl.textContent = [loc.region, loc.country].filter(Boolean).join(" • ");
      info.append(cityEl, regEl);

      const rmBtn = document.createElement("button");
      rmBtn.className = "weather-remove";
      rmBtn.title = "Remover local";
      rmBtn.textContent = "×";
      rmBtn.addEventListener("click", () => post("weather:removeLocation", { id: loc.id }));
      head.append(info, rmBtn);

      const main = document.createElement("div");
      main.className = "weather-main";
      const icon = document.createElement("div");
      icon.className = "weather-icon";
      icon.textContent = r ? r.icon : "🌤";
      const tempBox = document.createElement("div");
      const temp = document.createElement("div");
      temp.className = "weather-temp";
      temp.textContent = r && !r.error ? `${r.tempC.toFixed(1)}°C` : "-- °C";
      const cond = document.createElement("div");
      cond.className = "weather-cond";
      cond.textContent = r ? r.condition : (state.config?.weatherEnabled ? "Carregando..." : "Consulta desativada");
      tempBox.append(temp, cond);
      if (r && !r.error && Number.isFinite(Number(r.feelsLikeC))) {
        const feels = document.createElement("div");
        feels.className = "weather-feels";
        feels.textContent = `Sensação térmica: ${Number(r.feelsLikeC).toFixed(1)}°C`;
        tempBox.append(feels);
      }
      main.append(icon, tempBox);

      const det = document.createElement("div");
      det.className = "weather-details";
      const d1 = document.createElement("span");
      d1.textContent = r && !r.error ? `Mín ${r.minTempC}° / Máx ${r.maxTempC}°` : "Mín -- / Máx --";
      const d2 = document.createElement("span");
      d2.textContent = r && !r.error ? `💧 ${r.humidity}% • 💨 ${r.windKmh} km/h` : "";
      det.append(d1, d2);

      card.append(head, main, det);
      grid.appendChild(card);
    });
    renderHomeDashboard();
    renderDesktopPreview();
  }

  // Hardware Monitoring Rendering
  function renderHardware(hw) {
    if (!hw) return;

    $("sideCpu").textContent = hw.cpuTempC > 0 ? `${hw.cpuTempC.toFixed(0)} °C` : `${hw.cpuLoadPercent.toFixed(0)}%`;
    $("sideGpu").textContent = hw.gpuTempC > 0 ? `${hw.gpuTempC.toFixed(0)} °C` : "-- °C";
    const firstRpm = (hw.fans || []).find((f) => f.rpm > 0);
    $("sideFan").textContent = firstRpm ? `${Math.round(firstRpm.rpm)} RPM` : `${Math.round(hw.gpuFanPercent || 0)}%`;

    $("hwBackendsText").textContent = `Sensores ativos: ${(hw.activeBackends || []).join(" • ") || "Iniciando..."}`;
    $("adminBadge").classList.toggle("hidden", !!hw.isAdministrator);
    $("btnRestartAdmin").classList.toggle("hidden", !!hw.isAdministrator);

    $("cpuName").textContent = hw.cpuName || "CPU";
    $("cpuTemp").textContent = hw.cpuTempC > 0 ? `${hw.cpuTempC.toFixed(1)} °C` : "-- °C";
    $("cpuClock").textContent = hw.cpuClockMhz > 0 ? `${Math.round(hw.cpuClockMhz)} MHz` : "-- MHz";
    $("cpuLoad").textContent = `Uso: ${hw.cpuLoadPercent.toFixed(0)}%`;
    $("cpuPower").textContent = hw.cpuPowerWatts > 0 ? `${hw.cpuPowerWatts.toFixed(1)} W` : "";
    $("cpuLoadBar").style.width = `${Math.min(100, hw.cpuLoadPercent || 0)}%`;

    $("gpuName").textContent = hw.gpuName || "GPU";
    $("gpuTemp").textContent = hw.gpuTempC > 0 ? `${hw.gpuTempC.toFixed(1)} °C` : "-- °C";
    $("gpuClock").textContent = hw.gpuClockMhz > 0 ? `${Math.round(hw.gpuClockMhz)} MHz` : `Fan ${Math.round(hw.gpuFanPercent || 0)}%`;
    $("gpuLoad").textContent = `Uso: ${hw.gpuLoadPercent.toFixed(0)}%`;
    $("gpuVram").textContent = hw.gpuVramTotalMb > 0 ? `VRAM: ${Math.round(hw.gpuVramUsedMb)} / ${Math.round(hw.gpuVramTotalMb)} MB` : "";
    $("gpuPower").textContent = hw.gpuPowerWatts > 0 ? `${hw.gpuPowerWatts.toFixed(1)} W` : "";
    $("gpuLoadBar").style.width = `${Math.min(100, hw.gpuLoadPercent || 0)}%`;

    $("ramUsed").textContent = `${hw.ramUsedGb.toFixed(1)} GB`;
    $("ramTotal").textContent = `Total instalado: ${hw.ramTotalGb.toFixed(1)} GB`;
    $("ramPct").textContent = `${Math.round(hw.ramLoadPercent)}%`;
    $("ramBar").style.width = `${Math.min(100, hw.ramLoadPercent || 0)}%`;
    $("mbName").textContent = hw.motherboardName || "Placa-Mãe";
    $("uptimeText").textContent = `Ligado: ${hw.uptimeFormatted}`;

    const fansEl = $("fansList");
    fansEl.replaceChildren();
    const fans = hw.fans || [];
    $("fanCountBadge").textContent = `${fans.length} sensor${fans.length === 1 ? "" : "es"}`;

    if (fans.length === 0) {
      const p = document.createElement("div");
      p.className = "muted";
      p.textContent = hw.isAdministrator
        ? "Nenhum fan ativo reportando RPM agora (Zero RPM ativo)."
        : "Clique em 'Abrir como Admin' acima para ler os fans da Placa-Mãe (Super I/O).";
      fansEl.appendChild(p);
    } else {
      fans.forEach((f) => {
        const row = document.createElement("div");
        row.className = "fan-row";
        const top = document.createElement("div");
        top.className = "fan-row-top";
        const n = document.createElement("span");
        n.textContent = `${f.name} (${f.source})`;
        const v = document.createElement("span");
        v.textContent = f.rpm > 0 ? `${Math.round(f.rpm)} RPM${f.percent > 0 ? ` • ${Math.round(f.percent)}%` : ""}` : `${Math.round(f.percent)}%`;
        top.append(n, v);

        const bar = document.createElement("div");
        bar.className = "progress-bar";
        const fill = document.createElement("div");
        fill.className = "progress-fill lume";
        const pct = f.percent > 0 ? f.percent : Math.min(100, (f.rpm / 2400) * 100);
        fill.style.width = `${Math.min(100, Math.max(4, pct))}%`;
        bar.appendChild(fill);

        row.append(top, bar);
        fansEl.appendChild(row);
      });
    }

    const drivesEl = $("drivesList");
    drivesEl.replaceChildren();
    (hw.drives || []).forEach((d) => {
      const card = document.createElement("div");
      card.className = "drive-card";
      const top = document.createElement("div");
      top.className = "fan-row-top";
      const nm = document.createElement("span");
      nm.textContent = `${d.name} (${d.label})`;
      const tp = document.createElement("span");
      tp.className = "badge badge-lume";
      tp.textContent = d.tempC ? `${d.tempC.toFixed(0)} °C` : `${d.usedPercent}%`;
      top.append(nm, tp);

      const bar = document.createElement("div");
      bar.className = "progress-bar";
      const fill = document.createElement("div");
      fill.className = "progress-fill lume";
      fill.style.width = `${d.usedPercent}%`;
      bar.appendChild(fill);

      const foot = document.createElement("div");
      foot.className = "muted";
      foot.textContent = `${d.freeGb} GB livres de ${d.totalGb} GB`;
      card.append(top, bar, foot);
      drivesEl.appendChild(card);
    });

    state.cpuHistory.push(hw.cpuTempC > 0 ? hw.cpuTempC : hw.cpuLoadPercent);
    state.gpuHistory.push(hw.gpuTempC > 0 ? hw.gpuTempC : hw.gpuLoadPercent);
    if (state.cpuHistory.length > 60) state.cpuHistory.shift();

    // Update Home Bento Ring Gauges + Desktop Preview HUD
    state.lastHardware = hw;
    const circ = 238.76;
    const cpuTemp = hw.cpuTempC > 0 ? hw.cpuTempC : 0;
    const gpuTemp = hw.gpuTempC > 0 ? hw.gpuTempC : 0;
    const cpuRatio = Math.min(1, Math.max(0.08, (cpuTemp > 0 ? cpuTemp : hw.cpuLoadPercent) / 100));
    const gpuRatio = Math.min(1, Math.max(0.08, (gpuTemp > 0 ? gpuTemp : hw.gpuLoadPercent) / 100));
    if ($("homeCpuVal")) $("homeCpuVal").textContent = cpuTemp > 0 ? `${Math.round(cpuTemp)}°C` : `${Math.round(hw.cpuLoadPercent || 0)}%`;
    if ($("homeGpuVal")) $("homeGpuVal").textContent = gpuTemp > 0 ? `${Math.round(gpuTemp)}°C` : "--°C";
    if ($("homeCpuRing")) $("homeCpuRing").setAttribute("stroke-dashoffset", String((circ * (1 - cpuRatio)).toFixed(1)));
    if ($("homeGpuRing")) $("homeGpuRing").setAttribute("stroke-dashoffset", String((circ * (1 - gpuRatio)).toFixed(1)));
    if ($("homeRamPct")) $("homeRamPct").textContent = `${Math.round(hw.ramLoadPercent || 0)}%`;
    if ($("homeRamGb")) $("homeRamGb").textContent = `${(hw.ramUsedGb || 0).toFixed(1)} / ${(hw.ramTotalGb || 0).toFixed(1)} GB`;
    if ($("homeRamBar")) $("homeRamBar").style.width = `${Math.min(100, hw.ramLoadPercent || 0)}%`;

    if ($("dpHudCpu")) $("dpHudCpu").textContent = cpuTemp > 0 ? `${Math.round(cpuTemp)}°C` : `${Math.round(hw.cpuLoadPercent || 0)}%`;
    if ($("dpHudGpu")) $("dpHudGpu").textContent = gpuTemp > 0 ? `${Math.round(gpuTemp)}°C` : "--°C";
    if ($("dpHudRam")) $("dpHudRam").textContent = `${Math.round(hw.ramLoadPercent || 0)}%`;
    if ($("dpHudCpuBar")) $("dpHudCpuBar").style.width = `${Math.min(100, hw.cpuLoadPercent || 25)}%`;
    if ($("dpHudGpuBar")) $("dpHudGpuBar").style.width = `${Math.min(100, hw.gpuLoadPercent || 20)}%`;
    if (state.gpuHistory.length > 60) state.gpuHistory.shift();
    drawTempChart();
  }

  function drawTempChart() {
    const canvas = $("tempChart");
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    const w = canvas.width;
    const h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    ctx.strokeStyle = "rgba(148,163,184,0.12)";
    ctx.lineWidth = 1;
    ctx.fillStyle = "rgba(148,163,184,0.65)";
    ctx.font = "11px Segoe UI";
    [20, 40, 60, 80, 100].forEach((val) => {
      const y = h - ((val - 15) / 85) * (h - 24) - 12;
      ctx.beginPath();
      ctx.moveTo(36, y);
      ctx.lineTo(w - 10, y);
      ctx.stroke();
      ctx.fillText(`${val}°`, 6, y + 4);
    });

    function plot(arr, stroke, fill) {
      if (arr.length < 2) return;
      ctx.beginPath();
      arr.forEach((v, i) => {
        const x = 38 + (i / 59) * (w - 48);
        const clamped = Math.max(15, Math.min(100, v));
        const y = h - ((clamped - 15) / 85) * (h - 24) - 12;
        if (i === 0) ctx.moveTo(x, y);
        else ctx.lineTo(x, y);
      });
      ctx.strokeStyle = stroke;
      ctx.lineWidth = 2.4;
      ctx.stroke();

      const lastX = 38 + ((arr.length - 1) / 59) * (w - 48);
      ctx.lineTo(lastX, h - 12);
      ctx.lineTo(38, h - 12);
      ctx.closePath();
      ctx.fillStyle = fill;
      ctx.fill();
    }

    plot(state.cpuHistory, "#8CFF1A", "rgba(140,255,26,0.12)");
    plot(state.gpuHistory, "#00F0FF", "rgba(0,240,255,0.12)");
  }

  $("btnRestartAdmin").addEventListener("click", () => post("system:restartAdmin"));

  // Desktop Clock Events
  function emitClockConfig() {
    post("clock:update", {
      enabled: $("chkDesktopClock").checked,
      showDay: $("chkClockShowDay").checked,
      showDate: $("chkClockShowDate").checked,
      showTime: $("chkClockShowTime").checked,
      showSeconds: $("chkClockShowSec").checked,
      dayFont: $("selClockDayFont").value,
      dateFont: $("selClockDateFont").value,
      positionPreset: $("selClockPos").value,
      scale: parseFloat($("rngClockScale").value),
      letterSpacing: parseInt($("rngClockSpace").value, 10),
      opacity: parseFloat($("rngClockOpacity").value),
      textColor: $("colClockText").value,
      locked: !state.clockDragUnlocked,
      customX: -1,
      customY: -1
    });
  }

  ["chkDesktopClock", "selClockDayFont", "selClockDateFont", "selClockPos", "colClockText",
   "chkClockShowDay", "chkClockShowDate", "chkClockShowTime", "chkClockShowSec"].forEach((id) => {
    $(id).addEventListener("change", emitClockConfig);
    $(id).addEventListener("input", emitClockConfig);
  });

  ["rngClockScale", "rngClockSpace", "rngClockOpacity"].forEach((id) => {
    $(id).addEventListener("input", () => {
      $("lblClockScale").textContent = `${parseFloat($("rngClockScale").value).toFixed(2)}x`;
      $("lblClockSpace").textContent = `${$("rngClockSpace").value}`;
      $("lblClockOpacity").textContent = `${Math.round(parseFloat($("rngClockOpacity").value) * 100)}%`;
      emitClockConfig();
    });
  });

  $("btnClockImportFont").addEventListener("click", () => post("clock:pickFontFile"));
  $("btnClockDragMode").addEventListener("click", () => {
    state.clockDragUnlocked = !state.clockDragUnlocked;
    post("clock:dragMode", { enabled: state.clockDragUnlocked });
    $("btnClockDragMode").textContent = state.clockDragUnlocked
      ? "✥ Arraste Livre Ativo (Clique para Travar)"
      : "🔒 Relógio Travado (Clique para Destravar)";
    showToast(state.clockDragUnlocked
      ? "Relógio destravado! Clique e arraste diretamente na área de trabalho."
      : "Relógio travado (cliques passam através dele).");
  });

  // RGB Studio
  function renderRgbCatalog() {
    const grid = $("rgbEffectsGrid");
    grid.replaceChildren();
    state.rgbCatalog.forEach((ef) => {
      const card = document.createElement("button");
      card.className = "effect-card";
      card.dataset.effectId = ef.id;

      const head = document.createElement("div");
      head.className = "effect-head";
      const nm = document.createElement("span");
      nm.className = "effect-name";
      nm.textContent = ef.name;
      const cat = document.createElement("span");
      cat.className = "badge badge-purple";
      cat.textContent = ef.category;
      head.append(nm, cat);

      const desc = document.createElement("div");
      desc.className = "effect-desc";
      desc.textContent = ef.description;

      const sw = document.createElement("div");
      sw.className = "effect-swatches";
      [ef.defaultPrimary, ef.defaultSecondary, ef.defaultTertiary].forEach((hex) => {
        const d = document.createElement("span");
        d.className = "swatch";
        d.style.background = hex;
        sw.appendChild(d);
      });

      card.append(head, desc, sw);
      card.addEventListener("click", () => {
        if (!state.config?.rgb) return;
        state.config.rgb.globalEffectId = ef.id;
        state.config.rgb.primaryColor = ef.defaultPrimary;
        state.config.rgb.secondaryColor = ef.defaultSecondary;
        state.config.rgb.tertiaryColor = ef.defaultTertiary;
        syncUiFromConfig();
        emitRgbConfig();
      });

      grid.appendChild(card);
    });
    highlightActiveEffect(state.config?.rgb?.globalEffectId);
  }

  function highlightActiveEffect(effectId) {
    document.querySelectorAll(".effect-card").forEach((el) => {
      el.classList.toggle("active", el.dataset.effectId === effectId);
    });
  }

  function renderZones() {
    const grid = $("zonesGrid");
    grid.replaceChildren();
    const zones = state.config?.rgb?.zones;
    if (!zones) return;

    Object.keys(ZONE_LABELS).forEach((key) => {
      const z = zones[key] || { enabled: true, syncWithGlobal: true, effectId: "cyberpunk_wave", primaryColor: "#8CFF1A", secondaryColor: "#00F0FF", brightness: 1, speed: 1 };
      const card = document.createElement("div");
      card.className = "zone-card";

      const top = document.createElement("div");
      top.className = "zone-top";
      const title = document.createElement("span");
      title.textContent = ZONE_LABELS[key];
      const chkEn = document.createElement("input");
      chkEn.type = "checkbox";
      chkEn.checked = !!z.enabled;
      chkEn.addEventListener("change", () => { z.enabled = chkEn.checked; emitRgbConfig(); });
      top.append(title, chkEn);

      const syncLbl = document.createElement("label");
      syncLbl.className = "toggle-inline";
      const chkSync = document.createElement("input");
      chkSync.type = "checkbox";
      chkSync.checked = !!z.syncWithGlobal;
      const syncTxt = document.createElement("span");
      syncTxt.textContent = "Sincronizar com efeito global";
      syncLbl.append(chkSync, syncTxt);

      const customWrap = document.createElement("div");
      customWrap.style.display = z.syncWithGlobal ? "none" : "flex";
      customWrap.style.flexDirection = "column";
      customWrap.style.gap = "8px";

      const selEf = document.createElement("select");
      selEf.className = "select-sm";
      state.rgbCatalog.forEach((ef) => {
        const opt = document.createElement("option");
        opt.value = ef.id;
        opt.textContent = ef.name;
        if (ef.id === z.effectId) opt.selected = true;
        selEf.appendChild(opt);
      });
      selEf.addEventListener("change", () => { z.effectId = selEf.value; emitRgbConfig(); });

      const cRow = document.createElement("div");
      cRow.style.display = "flex";
      cRow.style.gap = "8px";
      const c1 = document.createElement("input");
      c1.type = "color";
      c1.value = z.primaryColor || "#8CFF1A";
      c1.style.flex = "1";
      c1.addEventListener("input", () => { z.primaryColor = c1.value; emitRgbConfig(); });
      const c2 = document.createElement("input");
      c2.type = "color";
      c2.value = z.secondaryColor || "#00F0FF";
      c2.style.flex = "1";
      c2.addEventListener("input", () => { z.secondaryColor = c2.value; emitRgbConfig(); });
      cRow.append(c1, c2);

      customWrap.append(selEf, cRow);

      chkSync.addEventListener("change", () => {
        z.syncWithGlobal = chkSync.checked;
        customWrap.style.display = z.syncWithGlobal ? "none" : "flex";
        emitRgbConfig();
      });

      card.append(top, syncLbl, customWrap);
      grid.appendChild(card);
    });
  }

  function renderProfiles(profiles) {
    const wrap = $("profilesList");
    wrap.replaceChildren();
    if (!profiles.length) {
      const m = document.createElement("span");
      m.className = "muted";
      m.textContent = "Nenhum perfil salvo ainda.";
      wrap.appendChild(m);
      return;
    }
    profiles.forEach((p) => {
      const chip = document.createElement("span");
      chip.className = "profile-chip";
      const lbl = document.createElement("span");
      lbl.textContent = p.name;
      lbl.addEventListener("click", () => post("rgb:loadProfile", { name: p.name }));
      const del = document.createElement("span");
      del.className = "del-x";
      del.textContent = "×";
      del.addEventListener("click", (e) => {
        e.stopPropagation();
        post("rgb:deleteProfile", { name: p.name });
      });
      chip.append(lbl, del);
      wrap.appendChild(chip);
    });
  }

  function emitRgbConfig() {
    if (!state.config?.rgb) return;
    const r = state.config.rgb;
    r.enabled = $("chkRgbPower").checked;
    r.primaryColor = $("colRgb1").value;
    r.secondaryColor = $("colRgb2").value;
    r.tertiaryColor = $("colRgb3").value;
    r.brightness = parseFloat($("rngRgbBright").value);
    r.speed = parseFloat($("rngRgbSpeed").value);
    r.reverseDirection = $("chkRgbReverse").checked;
    r.openRgbHost = $("inpOrgbHost").value.trim() || "127.0.0.1";
    r.openRgbPort = parseInt($("inpOrgbPort").value, 10) || 6742;
    r.autoConnectOpenRgb = $("chkAutoOrgb").checked;
    r.enableGigabyteHid = $("chkGigaHid").checked;
    post("rgb:update", r);
  }

  ["chkRgbPower", "colRgb1", "colRgb2", "colRgb3", "chkRgbReverse", "inpOrgbHost", "inpOrgbPort", "chkAutoOrgb", "chkGigaHid"].forEach((id) => {
    $(id).addEventListener("input", emitRgbConfig);
    $(id).addEventListener("change", emitRgbConfig);
  });

  $("rngRgbBright").addEventListener("input", () => {
    $("lblRgbBright").textContent = `${Math.round(parseFloat($("rngRgbBright").value) * 100)}%`;
    emitRgbConfig();
  });
  $("rngRgbSpeed").addEventListener("input", () => {
    $("lblRgbSpeed").textContent = `${parseFloat($("rngRgbSpeed").value).toFixed(1)}x`;
    emitRgbConfig();
  });

  $("btnRgbReconnect").addEventListener("click", () => {
    emitRgbConfig();
    post("rgb:reconnect");
  });
  $("btnSaveProfile").addEventListener("click", () => {
    const nm = $("inpProfileName").value.trim();
    if (!nm) return showToast("Digite um nome para o perfil RGB.");
    post("rgb:saveProfile", { name: nm });
    $("inpProfileName").value = "";
  });

  function renderRgbFrame(frame) {
    if (!frame) return;

    const fans = frame.fans || [];
    for (let i = 0; i < 6; i++) {
      const el = $(`visFan${i}`);
      if (!el) continue;
      const col = fans[(i * 2) % Math.max(1, fans.length)] || "#8CFF1A";
      el.style.borderColor = col;
      el.style.boxShadow = `0 0 18px ${col}, inset 0 0 10px ${col}`;
    }

    const ram = frame.ram || [];
    for (let i = 0; i < 4; i++) {
      const el = $(`visRam${i}`);
      if (!el) continue;
      const top = ram[(i * 2) % Math.max(1, ram.length)] || "#8CFF1A";
      const bot = ram[(i * 2 + 1) % Math.max(1, ram.length)] || "#00F0FF";
      el.style.background = `linear-gradient(180deg, ${top}, ${bot})`;
      el.style.boxShadow = `0 0 12px ${top}`;
    }

    const mb = frame.motherboard || [];
    if (mb.length >= 2) {
      const strip = $("visMoboStrip");
      strip.style.background = `linear-gradient(90deg, ${mb[0]}, ${mb[Math.floor(mb.length / 2)]}, ${mb[mb.length - 1]})`;
      strip.style.boxShadow = `0 0 14px ${mb[0]}`;
    }

    const gpu = frame.gpu || [];
    if (gpu.length >= 2) {
      const bar = $("visGpuBar");
      bar.style.background = `linear-gradient(90deg, ${gpu[0]}, ${gpu[gpu.length - 1]})`;
      bar.style.boxShadow = `0 0 14px ${gpu[0]}`;
    }

    const st = frame.strips || [];
    if (st.length >= 2) {
      const s = $("visArgStrip");
      s.style.background = `linear-gradient(90deg, ${st[0]}, ${st[Math.floor(st.length / 2)]}, ${st[st.length - 1]})`;
      s.style.boxShadow = `0 0 14px ${st[Math.floor(st.length / 2)]}`;
    }

    const pOrgb = $("pillOpenRgb");
    pOrgb.textContent = frame.openRgbConnected ? "OpenRGB: Conectado" : "OpenRGB: Aguardando";
    pOrgb.className = frame.openRgbConnected ? "badge badge-lume" : "badge badge-muted";

    const pGiga = $("pillGigaHid");
    if (frame.gigabyteHidConnected) {
      pGiga.textContent = "Gigabyte HID: Ativo";
      pGiga.className = "badge badge-lume";
    } else if (frame.gigabyteFusionDetected) {
      pGiga.textContent = "Gigabyte Fusion Detectado";
      pGiga.className = "badge badge-cyan";
    } else {
      pGiga.textContent = "Gigabyte HID: N/D";
      pGiga.className = "badge badge-muted";
    }

    const devEl = $("rgbDevicesList");
    devEl.replaceChildren();
    const devs = frame.devices || [];
    if (devs.length === 0) {
      const sp = document.createElement("span");
      sp.className = "muted";
      sp.textContent = "Modo Prévia Digital Twin ativo — conecte o OpenRGB SDK Server ou um controlador USB HID para sincronizar os LEDs físicos.";
      devEl.appendChild(sp);
    } else {
      devs.forEach((d) => {
        const pill = document.createElement("span");
        pill.className = "device-pill";
        pill.textContent = `✓ ${d.name} (${d.backend} • ${d.ledCount} LEDs)`;
        devEl.appendChild(pill);
      });
    }
  }

  // Crystal Dock & Mac Animations Events
  function updateDockModeControlsVisibility() {
    const mode = $("selDockDisplayMode").value;
    const isTrigger = mode === "taskbar_left" || mode === "taskbar_right";
    const wrapOffset = $("wrapDockTbOffset");
    const wrapHover = $("wrapDockExpandHover");
    if (wrapOffset) wrapOffset.style.display = isTrigger ? "" : "none";
    if (wrapHover) wrapHover.style.display = isTrigger ? "" : "none";
  }

  function emitDockConfig() {
    updateDockModeControlsVisibility();
    post("dock:update", {
      enabled: $("chkDock").checked,
      displayMode: $("selDockDisplayMode").value,
      expandOnHover: $("chkDockExpandHover").checked,
      taskbarOffsetPx: parseInt($("rngDockTbOffset").value, 10) || 0,
      glassStyle: $("selDockStyle").value,
      glassTintHex: $("colDockTint").value,
      glassOpacity: parseFloat($("rngDockOpacity").value),
      iconSize: parseInt($("rngDockIconSize").value, 10),
      magnificationScale: parseFloat($("rngDockMagScale").value),
      magnificationRange: parseFloat($("rngDockMagRange").value),
      magnificationLift: parseFloat($("rngDockMagLift").value),
      macMagnificationEnabled: $("chkDockMag").checked,
      macBounceEnabled: $("chkDockBounce").checked,
      crystalShimmerEnabled: $("chkDockShimmer").checked,
      showWindowsTaskbarPins: $("chkDockWinPins").checked,
      showRunningApps: $("chkDockRunning").checked,
      showPinnedShortcuts: $("chkDockPinned").checked,
      autoHide: $("chkDockAutoHide").checked
    });
  }

  ["chkDock", "selDockDisplayMode", "chkDockExpandHover", "selDockStyle", "colDockTint", "chkDockMag", "chkDockBounce",
   "chkDockShimmer", "chkDockWinPins", "chkDockRunning", "chkDockPinned", "chkDockAutoHide"].forEach((id) => {
    $(id).addEventListener("change", emitDockConfig);
    $(id).addEventListener("input", emitDockConfig);
  });

  ["rngDockTbOffset", "rngDockOpacity", "rngDockIconSize", "rngDockMagScale", "rngDockMagRange", "rngDockMagLift"].forEach((id) => {
    $(id).addEventListener("input", () => {
      $("lblDockTbOffset").textContent = `${$("rngDockTbOffset").value}px`;
      $("lblDockOpacity").textContent = `${Math.round(parseFloat($("rngDockOpacity").value) * 100)}%`;
      $("lblDockIconSize").textContent = `${$("rngDockIconSize").value}px`;
      $("lblDockMagScale").textContent = `${parseFloat($("rngDockMagScale").value).toFixed(2)}x`;
      $("lblDockMagRange").textContent = `${$("rngDockMagRange").value}px`;
      $("lblDockMagLift").textContent = `${$("rngDockMagLift").value}px`;
      emitDockConfig();
    });
  });

  $("btnDisableAllAnim").addEventListener("click", () => {
    $("chkDockMag").checked = false;
    $("chkDockBounce").checked = false;
    $("chkDockShimmer").checked = false;
    emitDockConfig();
    showToast("Todas as animações do Dock desativadas (Modo Ultra Leve).");
  });

  // Native Windows 11 Taskbar 100% Transparent & Crystal Glass Events
  function renderTaskbarStatus(st) {
    const badge = $("nativeTbStatusBadge");
    if (!badge || !st) return;
    badge.textContent = st.statusText || "Desativado (Barra padrão do Windows)";
    if (!st.active) {
      badge.className = "badge badge-muted";
    } else if (st.xamlTapConnected) {
      badge.className = "badge badge-lume";
    } else {
      badge.className = "badge badge-cyan";
    }
  }

  function emitNativeTaskbarConfig() {
    syncNativeTbModePills($("selNativeTbMode").value);
    post("taskbar:update", {
      crystalEnabled: $("chkNativeTaskbarCrystal").checked,
      mode: $("selNativeTbMode").value,
      tintHex: $("colNativeTbTint").value,
      opacity: parseFloat($("rngNativeTbOp").value),
      hideTopBorder: $("chkNativeTbHideBorder").checked,
      opaqueOnMaximized: $("chkNativeTbOpaqueMax").checked
    });
  }

  $("selNativeTbMode").addEventListener("change", () => {
    if ($("selNativeTbMode").value === "clear") {
      $("rngNativeTbOp").value = "0";
      $("lblNativeTbOp").textContent = "0%";
    } else if (parseFloat($("rngNativeTbOp").value) === 0) {
      $("rngNativeTbOp").value = "0.25";
      $("lblNativeTbOp").textContent = "25%";
    }
    emitNativeTaskbarConfig();
  });

  ["chkNativeTaskbarCrystal", "colNativeTbTint", "chkNativeTbHideBorder", "chkNativeTbOpaqueMax"].forEach((id) => {
    $(id).addEventListener("change", emitNativeTaskbarConfig);
    $(id).addEventListener("input", emitNativeTaskbarConfig);
  });
  $("rngNativeTbOp").addEventListener("input", () => {
    $("lblNativeTbOp").textContent = `${Math.round(parseFloat($("rngNativeTbOp").value) * 100)}%`;
    emitNativeTaskbarConfig();
  });

  $("btnNativeTbFullClear").addEventListener("click", () => {
    $("chkNativeTaskbarCrystal").checked = true;
    $("selNativeTbMode").value = "clear";
    $("rngNativeTbOp").value = "0";
    $("lblNativeTbOp").textContent = "0%";
    $("chkNativeTbHideBorder").checked = true;
    emitNativeTaskbarConfig();
    showToast("Barra de tarefas configurada como 100% transparente!");
  });

  $("btnNativeTbRestore").addEventListener("click", () => {
    $("chkNativeTaskbarCrystal").checked = false;
    emitNativeTaskbarConfig();
    showToast("Barra de tarefas padrão do Windows restaurada.");
  });

  // Desktop Shell & Game Mode Event Listeners
  function emitShellConfig() {
    const customList = $("inpCustomGames").value
      .split(",")
      .map((s) => s.trim())
      .filter(Boolean);

    post("shell:update", {
      topBarEnabled: $("chkTopBar").checked,
      topBarCrystalGlass: $("chkTopBarCrystal").checked,
      dockEnabled: $("chkDock").checked,
      desktopHudEnabled: $("chkHud").checked,
      hudPosition: $("selHudPos").value,
      hudOpacity: parseFloat($("rngHudOp").value),
      hudShowStorage: $("chkHudStorage").checked,
      hudLocked: $("chkHudLocked").checked,
      desktopWeatherEnabled: $("chkDesktopWeather").checked,
      desktopWeatherOpacity: parseFloat($("rngWeatherOp").value),
      desktopWeatherWidth: parseFloat($("rngWeatherWidth").value),
      desktopWeatherScale: parseFloat($("rngWeatherScale").value),
      desktopWeatherLocked: $("chkWeatherLocked").checked,
      spotlightHotkeyEnabled: $("chkSpotlight").checked,
      controlCenterHotkeyEnabled: $("chkControlCenterHotkey").checked,
      startMenuHotkeyEnabled: $("chkStartMenuHotkey").checked,
      startWithWindows: $("chkStartup").checked,
      minimizeToTray: $("chkTray").checked,
      gameModeEnabled: $("chkGameMode").checked,
      gameModeAction: $("selGameAction").value,
      customGameProcesses: customList
    });
  }

  ["chkTopBar", "chkTopBarCrystal", "chkHud", "selHudPos", "chkHudStorage", "chkHudLocked",
   "chkDesktopWeather", "chkWeatherLocked", "chkSpotlight", "chkControlCenterHotkey", "chkStartMenuHotkey", "chkStartup", "chkTray",
   "chkGameMode", "selGameAction", "inpCustomGames"].forEach((id) => {
    $(id).addEventListener("change", emitShellConfig);
  });

  // Windows System Theme & Transparent File Explorer Events
  function syncNativeTbModePills(mode) {
    document.querySelectorAll("#nativeTbModePills [data-tbmode]").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.tbmode === mode);
    });
  }

  document.querySelectorAll("#nativeTbModePills [data-tbmode]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const mode = btn.dataset.tbmode;
      $("selNativeTbMode").value = mode;
      syncNativeTbModePills(mode);
      if (mode === "clear") {
        $("rngNativeTbOp").value = 0;
        $("lblNativeTbOp").textContent = "0%";
      } else if (parseFloat($("rngNativeTbOp").value) === 0) {
        $("rngNativeTbOp").value = 0.28;
        $("lblNativeTbOp").textContent = "28%";
      }
      $("chkNativeTaskbarCrystal").checked = true;
      emitNativeTaskbarConfig();
    });
  });

  function updateExplorerPreview() {
    const win = $("explorerPreviewWin");
    if (!win) return;
    const enabled = $("chkExplorerGlass").checked;
    const op = parseInt($("rngExplorerOp").value, 10);
    const pct = Number.isNaN(op) ? 85 : Math.max(0, Math.min(100, op));
    win.style.opacity = enabled ? String(Math.max(0.06, pct / 100)) : "1";
    win.classList.toggle("acrylic", $("chkExplorerAcrylic").checked);
    const stage = $("explorerPreviewStage");
    const activeWp = findActiveWallpaperItem();
    if (stage && activeWp?.thumbUrl) {
      stage.style.backgroundImage = `url("${activeWp.thumbUrl}")`;
      stage.style.backgroundSize = "cover";
      stage.style.backgroundPosition = "center";
    }
  }

  function renderWindowsThemeState(wt) {
    const mode = wt?.mode || "dark";
    state.windowsThemeMode = mode;
    const badge = $("winThemeCurrentBadge");
    if (badge) {
      badge.textContent = mode === "light"
        ? "Tema Atual: Claro"
        : mode === "mixed_dark_shell"
          ? "Tema Atual: Misto"
          : "Tema Atual: Escuro";
    }
    document.querySelectorAll("#winThemeButtons [data-wintheme]").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.wintheme === mode);
    });
    document.querySelectorAll("[data-home-theme]").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.homeTheme === mode);
    });
  }

  document.querySelectorAll("#winThemeButtons [data-wintheme]").forEach((btn) => {
    btn.addEventListener("click", () => {
      post("windowsTheme:set", { mode: btn.dataset.wintheme });
    });
  });
  document.querySelectorAll("[data-home-theme]").forEach((btn) => {
    btn.addEventListener("click", () => {
      post("windowsTheme:set", { mode: btn.dataset.homeTheme });
    });
  });

  function emitExplorerGlassConfig() {
    const op = parseInt($("rngExplorerOp").value, 10);
    const clamped = Number.isNaN(op) ? 85 : Math.max(0, Math.min(100, op));
    $("lblExplorerOp").textContent = `${clamped}%`;
    if ($("homeExpOpLabel")) $("homeExpOpLabel").textContent = `${clamped}%`;
    if ($("rngHomeExplorerOp")) $("rngHomeExplorerOp").value = clamped;
    if ($("chkHomeExplorer")) $("chkHomeExplorer").checked = $("chkExplorerGlass").checked;
    updateExplorerPreview();
    post("explorerGlass:update", {
      enabled: $("chkExplorerGlass").checked,
      opacityPercent: clamped,
      enableAcrylicBackdrop: $("chkExplorerAcrylic").checked
    });
  }
  $("chkExplorerGlass").addEventListener("change", emitExplorerGlassConfig);
  $("chkExplorerAcrylic").addEventListener("change", emitExplorerGlassConfig);
  $("rngExplorerOp").addEventListener("input", emitExplorerGlassConfig);

  if ($("chkHomeExplorer")) {
    $("chkHomeExplorer").addEventListener("change", () => {
      $("chkExplorerGlass").checked = $("chkHomeExplorer").checked;
      emitExplorerGlassConfig();
    });
  }
  if ($("rngHomeExplorerOp")) {
    $("rngHomeExplorerOp").addEventListener("input", () => {
      $("rngExplorerOp").value = $("rngHomeExplorerOp").value;
      if (!$("chkExplorerGlass").checked) $("chkExplorerGlass").checked = true;
      emitExplorerGlassConfig();
    });
  }

  // Accent color swatch dots for Folders (Image 3)
  document.querySelectorAll("#shelfAccentSwatches [data-accent]").forEach((dot) => {
    dot.addEventListener("click", () => {
      $("colShelfAccent").value = dot.dataset.accent;
      emitGamesShelfConfig();
    });
  });

  function findActiveWallpaperItem() {
    const activePath = state.config?.activeWallpaperPath;
    if (!activePath || !Array.isArray(state.wallpapers)) return null;
    return state.wallpapers.find((w) => w.fullPath && w.fullPath.toLowerCase() === activePath.toLowerCase()) || null;
  }

  // Render Home Bento Dashboard (Ideia 2)
  function renderHomeDashboard() {
    const c = state.config;
    if (!c) return;

    // 1. Hero Active Wallpaper
    const activeWp = findActiveWallpaperItem();
    const imgEl = $("homeWpThumb");
    if (imgEl) {
      if (activeWp?.thumbUrl) {
        imgEl.src = activeWp.thumbUrl;
        imgEl.classList.remove("hidden");
      } else {
        imgEl.classList.add("hidden");
      }
    }
    if ($("homeWpTypeBadge")) {
      if (c.activeWallpaperType === "video") {
        $("homeWpTypeBadge").textContent = `▶ .MP4 ATIVO • ${Number(c.videoSpeed ?? 1).toFixed(2)}x`;
        $("homeWpTypeBadge").className = "badge badge-lume";
      } else if (c.activeWallpaperType === "image") {
        $("homeWpTypeBadge").textContent = "🖼 IMAGEM ATIVA";
        $("homeWpTypeBadge").className = "badge badge-cyan";
      } else {
        $("homeWpTypeBadge").textContent = "● Papel de Parede Padrão";
        $("homeWpTypeBadge").className = "badge badge-muted";
      }
    }
    if ($("homeWpName")) {
      const raw = c.activeWallpaperPath ? c.activeWallpaperPath.split(/[\\/]/).pop() : "";
      $("homeWpName").textContent = activeWp?.name || raw || "Selecione um papel de parede ou vídeo .MP4";
    }
    if ($("homeWpFolderBadge")) {
      $("homeWpFolderBadge").textContent = c.wallpaperFolder ? c.wallpaperFolder : "Nenhuma pasta selecionada";
    }

    // 2. Home Weather Summary
    const w0 = Array.isArray(state.weather) && state.weather.length > 0 ? state.weather[0] : null;
    if (w0) {
      const hasFeels = !w0.error && Number.isFinite(Number(w0.feelsLikeC));
      const feelsText = hasFeels ? `Sensação ${Number(w0.feelsLikeC).toFixed(1)}°C` : "";
      if ($("homeWeatherIcon")) $("homeWeatherIcon").textContent = w0.icon || "🌤";
      if ($("homeWeatherCity")) $("homeWeatherCity").textContent = w0.name || "Clima";
      if ($("homeWeatherDesc")) $("homeWeatherDesc").textContent = w0.condition || "";
      if ($("homeWeatherTemp")) $("homeWeatherTemp").textContent = w0.error ? "--°C" : `${Number(w0.tempC).toFixed(1)}°C`;
      if ($("homeWeatherFeels")) $("homeWeatherFeels").textContent = feelsText;
      if ($("dpWeatherTemp")) $("dpWeatherTemp").textContent = w0.error ? "--°C" : `${Number(w0.tempC).toFixed(1)}°C`;
      if ($("dpWeatherFeels")) $("dpWeatherFeels").textContent = feelsText;
      if ($("dpWeatherCity")) $("dpWeatherCity").textContent = `${w0.name || ""} • ${w0.condition || ""}`;
    } else {
      if ($("homeWeatherFeels")) $("homeWeatherFeels").textContent = "";
    }

    // 3. Home Explorer & Theme sync
    const exp = c.explorerGlass || {};
    const expOp = exp.opacityPercent ?? 85;
    if ($("chkHomeExplorer")) $("chkHomeExplorer").checked = !!exp.enabled;
    if ($("rngHomeExplorerOp")) $("rngHomeExplorerOp").value = expOp;
    if ($("homeExpOpLabel")) $("homeExpOpLabel").textContent = `${expOp}%`;

    // 4. Home Pastas no Desktop
    const fHost = $("homeFoldersList");
    if (fHost) {
      fHost.replaceChildren();
      const shelves = getShelvesList(c);
      shelves.slice(0, 4).forEach((sh) => {
        const row = document.createElement("div");
        row.className = "home-folder-row";
        const left = document.createElement("div");
        left.className = "home-folder-left";
        const dot = document.createElement("span");
        dot.className = "home-folder-dot";
        dot.style.background = sh.enabled ? (sh.accentHex || "#8CFF1A") : "rgba(148,163,184,0.35)";
        const label = document.createElement("span");
        label.textContent = `${sh.iconGlyph || "📁"} ${sh.title || "PASTA"}`;
        left.append(dot, label);
        const cnt = document.createElement("span");
        cnt.className = "muted";
        cnt.textContent = `${(sh.items || []).length} iten${(sh.items || []).length === 1 ? "" : "s"}`;
        row.append(left, cnt);
        row.addEventListener("click", () => {
          state.selectedShelfId = sh.id;
          switchTab("widgets");
          switchWidgetSubtab("sub-folders");
          renderShelvesUi(state.config);
        });
        fHost.appendChild(row);
      });
    }

    // 5. Home RGB Card
    const r = c.rgb || {};
    if ($("homeRgbBar")) {
      $("homeRgbBar").style.background = `linear-gradient(90deg, ${r.primaryColor || "#8CFF1A"}, ${r.secondaryColor || "#00E5FF"}, ${r.tertiaryColor || "#9B6BFF"})`;
      $("homeRgbBar").style.opacity = r.enabled ? String(Math.max(0.25, r.brightness ?? 0.9)) : "0.22";
    }
    if ($("homeRgbEffectName")) {
      const cat = (state.rgbCatalog || []).find((e) => e.id === r.globalEffectId);
      $("homeRgbEffectName").textContent = cat?.name || r.globalEffectId || "Aurora Boreal";
    }
    if ($("homeRgbStateBadge")) {
      $("homeRgbStateBadge").textContent = r.enabled ? "Ativo" : "Desligado";
      $("homeRgbStateBadge").className = r.enabled ? "badge badge-lume" : "badge badge-muted";
    }
    if ($("rngHomeRgbBright")) {
      $("rngHomeRgbBright").value = r.brightness ?? 0.9;
      $("homeRgbBrightLbl").textContent = `${Math.round((r.brightness ?? 0.9) * 100)}%`;
    }

    // 6. Home Quick Strip + Game Mode Pill
    if ($("homeTbState")) {
      const tbOn = !!(c.nativeTaskbar?.crystalEnabled);
      $("homeTbState").textContent = tbOn ? "ON" : "OFF";
      $("homeTbState").style.color = tbOn ? "var(--lume)" : "var(--muted)";
    }
    if ($("homeGameModePill")) {
      $("homeGameModePill").textContent = c.gameModeEnabled ? "● Modo Jogo: Ativo" : "○ Modo Jogo: Desativado";
      $("homeGameModePill").className = c.gameModeEnabled ? "badge badge-lume" : "badge badge-muted";
    }
  }

  // Live Miniature Desktop Preview in Pastas & Widgets (Ideia 3)
  function renderDesktopPreview() {
    const c = state.config;
    const canvas = $("desktopPreviewCanvas");
    if (!c || !canvas) return;

    const activeWp = findActiveWallpaperItem();
    if (activeWp?.thumbUrl) {
      canvas.style.backgroundImage = `url("${activeWp.thumbUrl}")`;
    }

    // Miniature Folders
    const layer = $("dpFoldersLayer");
    if (layer) {
      layer.replaceChildren();
      const shelves = getShelvesList(c).filter((s) => s.enabled);
      shelves.slice(0, 4).forEach((sh) => {
        const box = document.createElement("div");
        box.className = `dp-folder-box${sh.id === state.selectedShelfId ? " selected" : ""}`;
        const op = Math.max(0.15, Math.min(1, sh.opacity ?? 0.78));
        box.style.background = `rgba(7, 10, 14, ${(op * 0.88).toFixed(2)})`;
        box.style.borderColor = sh.accentHex || "#8CFF1A";

        const head = document.createElement("div");
        head.className = "dp-folder-head";
        head.style.color = sh.accentHex || "#8CFF1A";
        head.textContent = `${sh.iconGlyph || "📁"} ${sh.title || "PASTA"}`;

        const grid = document.createElement("div");
        grid.className = "dp-folder-grid";
        const count = Math.max(3, Math.min(6, (sh.items || []).length || 3));
        const sampleGlyphs = ["🎮", "⚡", "📁", "🚀", "★", "🛠"];
        for (let i = 0; i < count; i++) {
          const tile = document.createElement("div");
          tile.className = "dp-mini-tile";
          tile.style.opacity = String(Math.max(0.3, Math.min(1, sh.tileOpacity ?? 0.88)));
          tile.textContent = sampleGlyphs[i % sampleGlyphs.length];
          grid.appendChild(tile);
        }

        box.append(head, grid);
        box.addEventListener("click", () => {
          state.selectedShelfId = sh.id;
          switchWidgetSubtab("sub-folders");
          renderShelvesUi(state.config);
        });
        layer.appendChild(box);
      });
    }

    // Miniature Sticky Notes
    const notesLayer = $("dpNotesLayer");
    if (notesLayer) {
      notesLayer.replaceChildren();
      const notes = (c.desktopNotes || []).filter((n) => n.enabled);
      notes.slice(0, 3).forEach((nt) => {
        const box = document.createElement("div");
        box.className = `dp-note-box${nt.id === state.selectedNoteId ? " selected" : ""}`;
        const op = Math.max(0.2, Math.min(0.98, nt.opacity ?? 0.78));
        box.style.background = `rgba(7, 11, 16, ${(op * 0.90).toFixed(2)})`;
        box.style.borderColor = nt.accentHex || "#FACC15";

        const title = document.createElement("div");
        title.className = "dp-note-title";
        title.style.color = nt.accentHex || "#FACC15";
        title.textContent = `📝 ${nt.title || "ANOTAÇÃO"}`;

        const preview = document.createElement("div");
        preview.className = "dp-note-preview";
        preview.textContent = (nt.content || "Clique para escrever...").slice(0, 64);

        box.append(title, preview);
        box.addEventListener("click", () => {
          state.selectedNoteId = nt.id;
          switchWidgetSubtab("sub-notes");
          renderNotesUi(state.config);
        });
        notesLayer.appendChild(box);
      });
    }

    // Miniature Clock
    const clk = c.desktopClock || {};
    const clkBox = $("dpClockBox");
    if (clkBox) {
      clkBox.style.display = clk.enabled ? "" : "none";
      clkBox.style.opacity = String(Math.max(0.2, Math.min(1, clk.opacity ?? 0.95)));
      clkBox.style.color = clk.textColor || "#FFFFFF";
      const now = new Date();
      const days = ["DOMINGO", "SEGUNDA", "TERÇA", "QUARTA", "QUINTA", "SEXTA", "SÁBADO"];
      const months = ["JANEIRO", "FEVEREIRO", "MARÇO", "ABRIL", "MAIO", "JUNHO", "JULHO", "AGOSTO", "SETEMBRO", "OUTUBRO", "NOVEMBRO", "DEZEMBRO"];
      $("dpClockDay").style.display = clk.showDay !== false ? "" : "none";
      $("dpClockDate").style.display = clk.showDate !== false ? "" : "none";
      $("dpClockTime").style.display = clk.showTime !== false ? "" : "none";
      $("dpClockDay").textContent = days[now.getDay()].split("").join(" ");
      $("dpClockDate").textContent = `${String(now.getDate()).padStart(2, "0")} ${months[now.getMonth()]}, ${now.getFullYear()}`;
      $("dpClockTime").textContent = `- ${String(now.getHours()).padStart(2, "0")}:${String(now.getMinutes()).padStart(2, "0")} -`;
    }

    // Miniature HUD & Weather
    const hudBox = $("dpHudBox");
    if (hudBox) {
      hudBox.style.display = c.desktopHudEnabled ? "" : "none";
      hudBox.style.opacity = String(Math.max(0.2, Math.min(1, c.hudOpacity ?? 0.84)));
    }
    const wBox = $("dpWeatherBox");
    if (wBox) {
      wBox.style.display = c.desktopWeatherEnabled ? "" : "none";
      wBox.style.opacity = String(Math.max(0.2, Math.min(1, c.desktopWeatherOpacity ?? 0.78)));
    }
    const tb = $("dpTaskbar");
    if (tb) {
      const tbClear = c.nativeTaskbar?.crystalEnabled && c.nativeTaskbar?.mode === "clear";
      tb.style.background = tbClear ? "transparent" : "rgba(8, 12, 18, 0.65)";
      tb.style.borderTopColor = tbClear ? "transparent" : "rgba(255,255,255,0.08)";
    }
  }

  // Home Quick Action Buttons
  if ($("btnHomeSwapWp")) $("btnHomeSwapWp").addEventListener("click", () => switchTab("wallpapers"));
  if ($("btnHomeStopWp")) $("btnHomeStopWp").addEventListener("click", () => post("wallpaper:stopVideo"));
  if ($("homeWeatherCard")) $("homeWeatherCard").addEventListener("click", () => switchTab("monitor"));
  if ($("btnHomeSpotlight")) $("btnHomeSpotlight").addEventListener("click", () => post("shell:openSpotlight"));
  if ($("btnHomeControlCenter")) $("btnHomeControlCenter").addEventListener("click", () => post("controlcenter:open"));
  if ($("btnHomeStartMenu")) $("btnHomeStartMenu").addEventListener("click", () => post("startmenu:open"));
  if ($("btnHomeRestoreAll")) $("btnHomeRestoreAll").addEventListener("click", () => post("system:restoreAll"));
  if ($("btnHomeNewFolder")) {
    $("btnHomeNewFolder").addEventListener("click", () => {
      switchTab("widgets");
      switchWidgetSubtab("sub-folders");
      $("btnShelfNewCustom").click();
    });
  }
  if ($("btnHomeToggleTaskbar")) {
    $("btnHomeToggleTaskbar").addEventListener("click", () => {
      const next = !$("chkNativeTaskbarCrystal").checked;
      $("chkNativeTaskbarCrystal").checked = next;
      if (next) {
        $("selNativeTbMode").value = "clear";
        $("rngNativeTbOp").value = 0;
        $("lblNativeTbOp").textContent = "0%";
        syncNativeTbModePills("clear");
      }
      emitNativeTaskbarConfig();
    });
  }
  if ($("rngHomeRgbBright")) {
    $("rngHomeRgbBright").addEventListener("input", () => {
      const v = parseFloat($("rngHomeRgbBright").value);
      $("homeRgbBrightLbl").textContent = `${Math.round(v * 100)}%`;
      $("rngRgbBright").value = v;
      $("lblRgbBright").textContent = `${Math.round(v * 100)}%`;
      emitRgbGlobal();
    });
  }

  // Desktop Folders / Shelves UI & Events
  function getShelvesList(cfg) {
    const list = cfg?.desktopShelves;
    if (Array.isArray(list) && list.length > 0) return list;
    return cfg?.desktopGames ? [cfg.desktopGames] : [];
  }

  function getSelectedShelf(cfg) {
    const list = getShelvesList(cfg);
    if (list.length === 0) return null;
    const found = list.find((s) => s.id === state.selectedShelfId);
    if (found) return found;
    state.selectedShelfId = list[0].id || "games";
    return list[0];
  }

  function renderShelvesUi(cfg) {
    const list = getShelvesList(cfg);
    const tabsHost = $("shelfTabsList");
    if (!tabsHost) return;
    tabsHost.replaceChildren();

    const active = getSelectedShelf(cfg);
    list.forEach((sh) => {
      const btn = document.createElement("button");
      const isSelected = active && sh.id === active.id;
      btn.className = `tag-chip${isSelected ? " active" : ""}`;
      const statusDot = sh.enabled ? "● " : "○ ";
      btn.textContent = `${statusDot}${sh.iconGlyph || "📁"} ${sh.title || "PASTA"} (${(sh.items || []).length})`;
      if (isSelected) {
        btn.style.borderColor = sh.accentHex || "#8CFF1A";
        btn.style.color = "#fff";
      }
      btn.addEventListener("click", () => {
        state.selectedShelfId = sh.id;
        renderShelvesUi(state.config);
      });
      tabsHost.appendChild(btn);
    });

    if (!active) return;
    $("chkDesktopGames").checked = !!active.enabled;
    $("inpGamesTitle").value = active.title || "JOGOS";
    $("selShelfIcon").value = active.iconGlyph || "🎮";
    $("colShelfAccent").value = active.accentHex || "#8CFF1A";
    const gIcon = active.iconSize ?? 36;
    $("rngGamesIconSize").value = gIcon;
    $("lblGamesIconSize").textContent = `${gIcon}px`;
    const gTileOp = active.tileOpacity ?? 0.88;
    $("rngGamesTileOp").value = gTileOp;
    $("lblGamesTileOp").textContent = `${Math.round(gTileOp * 100)}%`;
    const gOp = active.opacity ?? 0.78;
    $("rngGamesOp").value = gOp;
    $("lblGamesOp").textContent = `${Math.round(gOp * 100)}%`;
    const gWidth = Math.round(active.width ?? 320);
    $("rngGamesWidth").value = gWidth;
    $("lblGamesWidth").textContent = `${gWidth}px`;
    $("chkGamesLocked").checked = !!active.locked;
    $("chkGamesMoveDesktop").checked = !!active.removeOriginalFromDesktop;
    $("lblGamesCount").textContent = String((active.items || []).length);
    $("btnShelfDelete").style.display = list.length > 1 ? "" : "none";
    document.querySelectorAll("#shelfAccentSwatches [data-accent]").forEach((dot) => {
      dot.classList.toggle("active", dot.dataset.accent.toLowerCase() === (active.accentHex || "#8CFF1A").toLowerCase());
    });
    renderDesktopPreview();
  }

  function emitGamesShelfConfig() {
    const active = getSelectedShelf(state.config);
    post("shelves:update", {
      id: active?.id || "games",
      enabled: $("chkDesktopGames").checked,
      title: $("inpGamesTitle").value.trim() || "PASTA",
      iconGlyph: $("selShelfIcon").value || "📁",
      accentHex: $("colShelfAccent").value || "#8CFF1A",
      iconSize: parseInt($("rngGamesIconSize").value, 10) || 36,
      tileOpacity: parseFloat($("rngGamesTileOp").value),
      opacity: parseFloat($("rngGamesOp").value),
      width: parseFloat($("rngGamesWidth").value),
      locked: $("chkGamesLocked").checked,
      removeOriginalFromDesktop: $("chkGamesMoveDesktop").checked
    });
  }
  ["chkDesktopGames", "inpGamesTitle", "selShelfIcon", "colShelfAccent", "chkGamesLocked", "chkGamesMoveDesktop"].forEach((id) => {
    $(id).addEventListener("change", emitGamesShelfConfig);
  });
  $("colShelfAccent").addEventListener("input", emitGamesShelfConfig);
  ["rngGamesIconSize", "rngGamesTileOp", "rngGamesOp", "rngGamesWidth"].forEach((id) => {
    $(id).addEventListener("input", () => {
      $("lblGamesIconSize").textContent = `${$("rngGamesIconSize").value}px`;
      $("lblGamesTileOp").textContent = `${Math.round(parseFloat($("rngGamesTileOp").value) * 100)}%`;
      $("lblGamesOp").textContent = `${Math.round(parseFloat($("rngGamesOp").value) * 100)}%`;
      $("lblGamesWidth").textContent = `${Math.round(parseFloat($("rngGamesWidth").value))}px`;
      emitGamesShelfConfig();
    });
  });
  $("btnShelfNewCustom").addEventListener("click", () => {
    const name = prompt("Nome da nova pasta no Desktop (ex: Trabalho, Utilitários, Design):", "PROGRAMAS");
    if (name === null) return;
    const clean = name.trim();
    if (!clean) return;
    post("shelves:create", { title: clean, iconGlyph: "📁", accentHex: "#00F0FF" });
  });
  document.querySelectorAll("#shelfPresetCreateBar [data-new-title]").forEach((btn) => {
    btn.addEventListener("click", () => {
      post("shelves:create", {
        title: btn.dataset.newTitle,
        iconGlyph: btn.dataset.newIcon || "📁",
        accentHex: btn.dataset.newAccent || "#00F0FF"
      });
    });
  });
  $("btnGamesClear").addEventListener("click", () => {
    const active = getSelectedShelf(state.config);
    if (confirm(`Remover todos os atalhos da pasta "${active?.title || "JOGOS"}"? (Seus programas/jogos no PC não serão apagados.)`)) {
      post("shelves:clear", { id: active?.id || "games" });
    }
  });
  $("btnShelfDelete").addEventListener("click", () => {
    const active = getSelectedShelf(state.config);
    if (!active) return;
    if (confirm(`Excluir a pasta "${active.title}" do Desktop? (Seus programas/jogos no PC não serão apagados.)`)) {
      post("shelves:delete", { id: active.id });
    }
  });

  // Hot Corners Events
  function emitHotCornersConfig() {
    post("hotcorners:update", {
      enabled: $("chkHotCorners").checked,
      topLeft: $("selHcTL").value,
      topRight: $("selHcTR").value,
      bottomLeft: $("selHcBL").value,
      bottomRight: $("selHcBR").value,
      dwellMs: parseInt($("rngHcDwell").value, 10) || 280
    });
  }
  ["chkHotCorners", "selHcTL", "selHcTR", "selHcBL", "selHcBR"].forEach((id) => {
    $(id).addEventListener("change", emitHotCornersConfig);
  });
  $("rngHcDwell").addEventListener("input", () => {
    $("lblHcDwell").textContent = `${$("rngHcDwell").value}ms`;
    emitHotCornersConfig();
  });

  // Start Menu Events
  function emitStartMenuConfig() {
    post("startmenu:update", {
      enabled: true,
      stylePreset: state.config?.startMenu?.stylePreset || "escuro_elegante",
      blurRadius: parseFloat($("rngSmBlur").value),
      darkenAmount: parseFloat($("rngSmDarken").value) / 100.0,
      veilAmount: parseFloat($("rngSmVeil").value) / 100.0,
      iconSize: parseInt($("rngSmIcon").value, 10),
      tintColor: $("colSmTint").value
    });
  }
  ["rngSmBlur", "rngSmDarken", "rngSmVeil", "rngSmIcon"].forEach((id) => {
    $(id).addEventListener("input", () => {
      $("lblSmBlur").textContent = `${$("rngSmBlur").value}px`;
      $("lblSmDarken").textContent = `${$("rngSmDarken").value}%`;
      $("lblSmVeil").textContent = `${$("rngSmVeil").value}%`;
      $("lblSmIcon").textContent = `${$("rngSmIcon").value}px`;
      emitStartMenuConfig();
    });
  });
  $("colSmTint").addEventListener("input", emitStartMenuConfig);
  document.querySelectorAll("#startMenuPresetGroup .tag-chip").forEach((btn) => {
    btn.addEventListener("click", () => post("startmenu:applyPreset", { preset: btn.dataset.preset }));
  });
  $("btnOpenStartMenu").addEventListener("click", () => post("startmenu:open"));
  $("btnStartMenuLaunch2").addEventListener("click", () => post("startmenu:open"));
  $("btnOpenControlCenter").addEventListener("click", () => post("controlcenter:open"));

  // Safe In-App Update & GitHub Shortcuts Events
  function emitUpdateConfig() {
    post("updates:saveConfig", {
      releasesRepo: $("inpUpdateRepo").value.trim() || "Pegazuswarri0R/visual-lume",
      autoNotify: $("chkUpdateAutoNotify").checked,
      lastSeenVersion: "1.10.1"
    });
  }
  function triggerUpdateCheck() {
    emitUpdateConfig();
    $("updateStatusBox").textContent = "Verificando atualizações no GitHub...";
    $("updateReleaseBox").classList.add("hidden");
    post("updates:check");
  }
  function triggerUpdateDownload() {
    const info = state.latestUpdateInfo;
    if (!info || !info.downloadUrl) {
      post("updates:openReleasePage", { url: info?.releaseUrl || "" });
      return;
    }
    const label = info.isPortableMode
      ? "Baixando pacote Portable oficial e verificando SHA-256..."
      : "Baixando instalador oficial e verificando SHA-256...";
    $("btnBannerUpdateNow").disabled = true;
    $("btnDownloadUpdate").disabled = true;
    $("updateStatusBox").textContent = label;
    $("updateProgressWrap").classList.remove("hidden");
    $("updateProgressBar").style.width = "3%";
    $("updateBannerProgressWrap").classList.remove("hidden");
    $("updateBannerProgressBar").style.width = "3%";
    $("updateBannerStatus").classList.remove("hidden");
    $("updateBannerStatus").textContent = label;
    post("updates:download", { downloadUrl: info.downloadUrl, assetName: info.assetName });
  }

  $("inpUpdateRepo").addEventListener("change", emitUpdateConfig);
  $("chkUpdateAutoNotify").addEventListener("change", emitUpdateConfig);
  $("btnCheckUpdates").addEventListener("click", triggerUpdateCheck);
  $("btnSecCheckNow").addEventListener("click", triggerUpdateCheck);
  $("btnSideUpdates").addEventListener("click", () => {
    if (state.latestUpdateInfo && state.latestUpdateInfo.updateAvailable) {
      $("updateBanner").classList.remove("hidden");
      switchTab("security");
    } else {
      triggerUpdateCheck();
    }
  });
  ["btnSideGitHub", "btnSecOpenGitHub", "btnOpenGitHubCard", "btnBannerGitHub"].forEach((id) => {
    const el = $(id);
    if (el) el.addEventListener("click", () => post("shell:openGitHub"));
  });
  $("btnOpenReleasePage").addEventListener("click", () => {
    post("updates:openReleasePage", { url: state.latestUpdateInfo?.releaseUrl || "" });
  });
  $("btnBannerNotes").addEventListener("click", () => switchTab("security"));
  $("btnBannerDismiss").addEventListener("click", () => $("updateBanner").classList.add("hidden"));
  $("btnBannerUpdateNow").addEventListener("click", triggerUpdateDownload);
  $("btnDownloadUpdate").addEventListener("click", triggerUpdateDownload);
  if ($("homeUpdatePill")) {
    $("homeUpdatePill").addEventListener("click", () => {
      $("updateBanner").classList.remove("hidden");
      switchTab("security");
    });
  }

  function renderUpdateResult(res) {
    if (!res) return;
    state.latestUpdateInfo = res;
    $("updateStatusBox").textContent = res.statusMessage || "Verificação concluída.";

    const homePill = $("homeUpdatePill");
    if (res.updateAvailable) {
      const modeTag = res.isPortableMode ? "Portable" : "Instalador Full";
      const sizePart = res.assetSizeFormatted ? ` • ${res.assetSizeFormatted}` : "";
      $("sideUpdateDot").classList.remove("hidden");
      $("btnSideUpdates").classList.add("has-update");
      $("updateBanner").classList.remove("hidden");
      $("updateBannerTitle").textContent = `Visual Lume v${res.latestVersion} disponível! (${modeTag}${sizePart})`;
      $("updateBannerSubtitle").textContent = res.releaseName
        ? `${res.releaseName} — Clique em Baixar e Instalar Agora para atualizar preservando suas configurações.`
        : "Nova versão encontrada no GitHub. Clique para baixar e instalar preservando suas configurações.";
      if (homePill) {
        homePill.textContent = `✨ Atualizar para v${res.latestVersion}`;
        homePill.classList.remove("hidden");
      }

      $("updateReleaseBox").classList.remove("hidden");
      $("updateReleaseTitle").textContent = `${res.releaseName || "v" + res.latestVersion} — Novidades`;
      $("updateReleaseNotes").textContent = res.releaseNotes || "";

      if (!res.isAutomatic) {
        showToast(`Nova versão disponível: Visual Lume v${res.latestVersion}!`);
      }
    } else {
      $("sideUpdateDot").classList.add("hidden");
      $("btnSideUpdates").classList.remove("has-update");
      $("updateBanner").classList.add("hidden");
      $("updateReleaseBox").classList.add("hidden");
      if (homePill) homePill.classList.add("hidden");

      if (!res.isAutomatic) {
        showToast(res.statusMessage || "Visual Lume está atualizado!");
      }
    }
  }
  $("rngHudOp").addEventListener("input", () => {
    $("lblHudOp").textContent = `${Math.round(parseFloat($("rngHudOp").value) * 100)}%`;
    emitShellConfig();
  });
  function syncWeatherSliders(op, wid, scl) {
    $("rngWeatherOp").value = op;
    $("rngWeatherOpQuick").value = op;
    $("lblWeatherOp").textContent = `${Math.round(op * 100)}%`;
    $("lblWeatherOpQuick").textContent = `${Math.round(op * 100)}%`;
    $("rngWeatherWidth").value = wid;
    $("rngWeatherWidthQuick").value = wid;
    $("lblWeatherWidth").textContent = `${Math.round(wid)}px`;
    $("lblWeatherWidthQuick").textContent = `${Math.round(wid)}px`;
    $("rngWeatherScale").value = scl;
    $("rngWeatherScaleQuick").value = scl;
    $("lblWeatherScale").textContent = `${Number(scl).toFixed(2)}x`;
    $("lblWeatherScaleQuick").textContent = `${Number(scl).toFixed(2)}x`;
    emitShellConfig();
  }

  $("rngWeatherOp").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOp").value), parseFloat($("rngWeatherWidth").value), parseFloat($("rngWeatherScale").value)));
  $("rngWeatherOpQuick").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOpQuick").value), parseFloat($("rngWeatherWidth").value), parseFloat($("rngWeatherScale").value)));
  $("rngWeatherWidth").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOp").value), parseFloat($("rngWeatherWidth").value), parseFloat($("rngWeatherScale").value)));
  $("rngWeatherWidthQuick").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOp").value), parseFloat($("rngWeatherWidthQuick").value), parseFloat($("rngWeatherScale").value)));
  $("rngWeatherScale").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOp").value), parseFloat($("rngWeatherWidth").value), parseFloat($("rngWeatherScale").value)));
  $("rngWeatherScaleQuick").addEventListener("input", () => syncWeatherSliders(parseFloat($("rngWeatherOp").value), parseFloat($("rngWeatherWidth").value), parseFloat($("rngWeatherScaleQuick").value)));
  $("btnWeatherMatchHud").addEventListener("click", () => {
    syncWeatherSliders(parseFloat($("rngHudOp").value), 305, 1.0);
    showToast("Largura (305px) e opacidade do Clima igualadas ao HUD!");
  });

  $("btnTestSpotlight").addEventListener("click", () => post("shell:openSpotlight"));
  $("btnRestoreAll").addEventListener("click", () => post("system:restoreAll"));
  const lnkCredit = $("lnkXerifeCredit");
  if (lnkCredit) {
    lnkCredit.addEventListener("click", (e) => {
      e.preventDefault();
      post("shell:openCreditUrl");
    });
  }

  if ($("btnLaunchOpenRgb")) {
    $("btnLaunchOpenRgb").addEventListener("click", () => post("rgb:launchOpenRgb"));
  }
  if ($("btnDownloadOpenRgb")) {
    $("btnDownloadOpenRgb").addEventListener("click", () => post("rgb:downloadOpenRgb"));
  }

  // ==================== DESKTOP STICKY NOTES & CLOUD SYNC (GOOGLE DRIVE / ONEDRIVE) ====================
  function getActiveNote(c) {
    const notes = c?.desktopNotes || [];
    if (notes.length === 0) return null;
    if (!state.selectedNoteId || !notes.some((n) => n.id === state.selectedNoteId)) {
      state.selectedNoteId = notes[0].id;
    }
    return notes.find((n) => n.id === state.selectedNoteId) || notes[0];
  }

  function renderNotesUi(c) {
    if (!c) return;
    const notes = c.desktopNotes || [];
    const tabsEl = $("noteTabsList");
    const editorWrap = $("noteEditorWrap");
    const emptyHint = $("noteEmptyHint");
    if (!tabsEl || !editorWrap || !emptyHint) return;

    tabsEl.replaceChildren();
    const active = getActiveNote(c);

    notes.forEach((nt) => {
      const btn = document.createElement("button");
      btn.className = `tag-chip${active && nt.id === active.id ? " active" : ""}`;
      btn.textContent = `${nt.enabled ? "● " : "○ "}📝 ${nt.title || "Nota"}`;
      btn.addEventListener("click", () => {
        state.selectedNoteId = nt.id;
        renderNotesUi(state.config);
        renderDesktopPreview();
      });
      tabsEl.appendChild(btn);
    });

    if (!active) {
      editorWrap.classList.add("hidden");
      emptyHint.classList.remove("hidden");
    } else {
      emptyHint.classList.add("hidden");
      editorWrap.classList.remove("hidden");
      $("chkDesktopNoteEnabled").checked = !!active.enabled;
      if (document.activeElement !== $("inpNoteTitle"))
        $("inpNoteTitle").value = active.title || "ANOTAÇÕES";
      if (document.activeElement !== $("txtNoteContent"))
        $("txtNoteContent").value = active.content || "";
      const accent = (active.accentHex || "#FACC15").toUpperCase();
      $("colNoteAccent").value = accent;
      document.querySelectorAll("#noteColorSwatches .color-dot-btn").forEach((dot) => {
        dot.classList.toggle("active", (dot.dataset.noteColor || "").toUpperCase() === accent);
      });
      const op = active.opacity ?? 0.78;
      $("rngNoteOp").value = op;
      $("lblNoteOp").textContent = `${Math.round(op * 100)}%`;
      const fs = active.fontSize ?? 13;
      $("rngNoteFont").value = fs;
      $("lblNoteFont").textContent = `${fs}px`;
      const w = active.width ?? 300;
      $("rngNoteWidth").value = w;
      $("lblNoteWidth").textContent = `${Math.round(w)}px`;
      const h = active.height ?? 250;
      $("rngNoteHeight").value = h;
      $("lblNoteHeight").textContent = `${Math.round(h)}px`;
      $("chkNoteLocked").checked = !!active.locked;
    }

    // Cloud Sync controls
    const sync = c.notesSync || {};
    $("chkNotesSyncEnabled").checked = !!sync.enabled;
    if (document.activeElement !== $("inpNotesSyncSubfolder"))
      $("inpNotesSyncSubfolder").value = sync.subfolderName || "Visual Lume Notas";
    $("chkNotesAutoSync").checked = sync.autoSync !== false;
    $("chkNotesExportMd").checked = sync.exportMarkdownFiles !== false;
    const prov = sync.provider || "auto";
    document.querySelectorAll("#notesCloudProviderGrid .cloud-provider-card").forEach((card) => {
      card.classList.toggle("active", card.dataset.cloudProvider === prov);
    });
    if (sync.customFolderPath && $("lblCustomSyncPath")) {
      $("lblCustomSyncPath").textContent = sync.customFolderPath;
      $("lblCustomSyncPath").title = sync.customFolderPath;
    }
  }

  function renderNotesSyncStatus(st) {
    if (!st) return;
    state.notesSyncStatus = st;
    if ($("badgeGDriveDetect")) {
      $("badgeGDriveDetect").textContent = st.googleDriveDetected ? "Detectado" : "Não encontrado";
      $("badgeGDriveDetect").className = st.googleDriveDetected ? "badge badge-lume" : "badge badge-muted";
    }
    if ($("lblGDrivePath")) {
      $("lblGDrivePath").textContent = st.googleDriveDetected ? st.googleDrivePath : "Instale o Google Drive PC ou escolha pasta";
      $("lblGDrivePath").title = st.googleDrivePath || "";
    }
    if ($("badgeOneDriveDetect")) {
      $("badgeOneDriveDetect").textContent = st.oneDriveDetected ? "Detectado" : "Não encontrado";
      $("badgeOneDriveDetect").className = st.oneDriveDetected ? "badge badge-lume" : "badge badge-muted";
    }
    if ($("lblOneDrivePath")) {
      $("lblOneDrivePath").textContent = st.oneDriveDetected ? st.oneDrivePath : "OneDrive não detectado neste usuário";
      $("lblOneDrivePath").title = st.oneDrivePath || "";
    }
    if ($("btnNotesGetGDrive")) {
      $("btnNotesGetGDrive").classList.toggle("hidden", !!st.googleDriveDetected);
    }
    if ($("notesSyncStatusBox")) {
      const folderPart = st.resolvedSyncFolder ? ` — Pasta: ${st.resolvedSyncFolder}` : "";
      $("notesSyncStatusBox").textContent = `${st.statusMessage || ""}${folderPart}`;
    }
    if (st.activeProvider && st.activeProvider !== "none") {
      const curProv = state.config?.notesSync?.provider || "auto";
      if (curProv === "auto") {
        document.querySelectorAll("#notesCloudProviderGrid .cloud-provider-card").forEach((card) => {
          card.classList.toggle("active", card.dataset.cloudProvider === st.activeProvider);
        });
      }
    }
  }

  let noteContentTimer = null;
  function emitNoteUpdate() {
    if (!state.selectedNoteId) return;
    post("notes:update", {
      id: state.selectedNoteId,
      enabled: $("chkDesktopNoteEnabled").checked,
      title: $("inpNoteTitle").value.trim() || "ANOTAÇÕES",
      content: $("txtNoteContent").value,
      accentHex: $("colNoteAccent").value,
      opacity: parseFloat($("rngNoteOp").value),
      fontSize: parseInt($("rngNoteFont").value, 10),
      width: parseFloat($("rngNoteWidth").value),
      height: parseFloat($("rngNoteHeight").value),
      locked: $("chkNoteLocked").checked
    });
  }

  function emitNotesSyncConfig(overrideProvider = null) {
    const provider = overrideProvider || state.config?.notesSync?.provider || "auto";
    post("notes:syncConfig", {
      enabled: $("chkNotesSyncEnabled").checked,
      provider,
      subfolderName: $("inpNotesSyncSubfolder").value.trim() || "Visual Lume Notas",
      autoSync: $("chkNotesAutoSync").checked,
      exportMarkdownFiles: $("chkNotesExportMd").checked,
      customFolderPath: state.config?.notesSync?.customFolderPath || ""
    });
  }

  if ($("btnNoteNewCustom")) {
    $("btnNoteNewCustom").addEventListener("click", () => {
      const nextNum = (state.config?.desktopNotes?.length || 0) + 1;
      post("notes:create", { title: `ANOTAÇÃO ${nextNum}`, content: "", accentHex: "#FACC15" });
    });
  }
  document.querySelectorAll("#notePresetCreateBar .tag-chip").forEach((chip) => {
    chip.addEventListener("click", () => {
      post("notes:create", {
        title: chip.dataset.noteTitle || "ANOTAÇÃO",
        accentHex: chip.dataset.noteAccent || "#FACC15",
        content: chip.dataset.noteContent || ""
      });
    });
  });
  ["chkDesktopNoteEnabled", "chkNoteLocked", "colNoteAccent"].forEach((id) => {
    if ($(id)) $(id).addEventListener("change", emitNoteUpdate);
  });
  if ($("inpNoteTitle")) {
    $("inpNoteTitle").addEventListener("input", () => {
      clearTimeout(noteContentTimer);
      noteContentTimer = setTimeout(emitNoteUpdate, 350);
    });
  }
  if ($("txtNoteContent")) {
    $("txtNoteContent").addEventListener("input", () => {
      clearTimeout(noteContentTimer);
      noteContentTimer = setTimeout(emitNoteUpdate, 450);
    });
  }
  document.querySelectorAll("#noteColorSwatches .color-dot-btn").forEach((dot) => {
    dot.addEventListener("click", () => {
      const hex = dot.dataset.noteColor || "#FACC15";
      $("colNoteAccent").value = hex;
      document.querySelectorAll("#noteColorSwatches .color-dot-btn").forEach((d) => d.classList.remove("active"));
      dot.classList.add("active");
      emitNoteUpdate();
    });
  });
  ["rngNoteOp", "rngNoteFont", "rngNoteWidth", "rngNoteHeight"].forEach((id) => {
    if ($(id)) {
      $(id).addEventListener("input", () => {
        $("lblNoteOp").textContent = `${Math.round(parseFloat($("rngNoteOp").value) * 100)}%`;
        $("lblNoteFont").textContent = `${$("rngNoteFont").value}px`;
        $("lblNoteWidth").textContent = `${$("rngNoteWidth").value}px`;
        $("lblNoteHeight").textContent = `${$("rngNoteHeight").value}px`;
        emitNoteUpdate();
      });
    }
  });
  if ($("btnNoteDelete")) {
    $("btnNoteDelete").addEventListener("click", () => {
      if (state.selectedNoteId) post("notes:delete", { id: state.selectedNoteId });
    });
  }
  document.querySelectorAll("#notesCloudProviderGrid .cloud-provider-card").forEach((card) => {
    card.addEventListener("click", () => {
      const prov = card.dataset.cloudProvider || "auto";
      if (prov === "custom") {
        post("notes:pickFolder");
        return;
      }
      $("chkNotesSyncEnabled").checked = true;
      emitNotesSyncConfig(prov);
    });
  });
  ["chkNotesSyncEnabled", "chkNotesAutoSync", "chkNotesExportMd"].forEach((id) => {
    if ($(id)) $(id).addEventListener("change", () => emitNotesSyncConfig());
  });
  if ($("inpNotesSyncSubfolder")) {
    $("inpNotesSyncSubfolder").addEventListener("change", () => emitNotesSyncConfig());
  }
  if ($("btnNotesSyncNow")) $("btnNotesSyncNow").addEventListener("click", () => post("notes:syncNow"));
  if ($("btnNotesPickFolder")) $("btnNotesPickFolder").addEventListener("click", () => post("notes:pickFolder"));
  if ($("btnNotesOpenFolder")) $("btnNotesOpenFolder").addEventListener("click", () => post("notes:openFolder"));
  if ($("btnNotesGetGDrive")) $("btnNotesGetGDrive").addEventListener("click", () => post("notes:downloadGoogleDrive"));

  // ==================== GAMDIAS DIGITAL DISPLAY (NATIVE WIN32 USB HID) ====================
  function renderGamdiasStatus(st) {
    if (!st) return;
    state.gamdiasStatus = st;

    const badge = $("gamdiasStateBadge");
    const lcdScreen = $("gamdiasLcdScreen");
    const lcdSensor = $("gamdiasLcdSensor");
    const lcdTemp = $("gamdiasLcdTemp");
    const devName = $("gamdiasDeviceName");
    const devMeta = $("gamdiasDeviceMeta");
    const statusBox = $("gamdiasStatusBox");

    if (badge) {
      if (st.state === "connected") {
        badge.textContent = st.isGameModeActive ? "🎮 Ativo (Modo Jogo)" : "● Conectado";
        badge.className = "badge badge-lume";
      } else if (st.state === "waiting_sensor") {
        badge.textContent = "● Detectado (Aguardando Sensor)";
        badge.className = "badge badge-cyan";
      } else if (st.state === "yielded_zeus") {
        badge.textContent = "⏸ ZEUS CAST Ativo";
        badge.className = "badge badge-amber";
      } else if (st.state === "disabled") {
        badge.textContent = "○ Desativado";
        badge.className = "badge badge-muted";
      } else {
        badge.textContent = "○ Não Detectado";
        badge.className = "badge badge-muted";
      }
    }

    if (lcdScreen) {
      lcdScreen.classList.toggle("connected", st.state === "connected");
      lcdScreen.classList.toggle("alarm", !!st.alarmFlashing);
    }
    if (lcdSensor) lcdSensor.textContent = st.activeSensorLabel || "CPU";
    if (lcdTemp) {
      lcdTemp.textContent = st.state === "connected" && st.lastTempC > 0
        ? `${Number(st.lastTempC).toFixed(1)}°C`
        : "--.-°C";
    }
    if (devName) {
      devName.textContent = st.deviceName
        ? st.deviceName
        : (st.zeusCastRunning ? "Controle cedido ao ZEUS CAST" : "Nenhum painel GAMDIAS detectado");
    }
    if (devMeta) {
      if (st.deviceId) {
        const gmTxt = st.keepActiveInGameMode ? "Ativo no Modo Jogo" : "Pausa no Modo Jogo";
        devMeta.textContent = `USB HID ${st.deviceId} • 65 bytes Output Report • ${gmTxt}`;
      } else {
        devMeta.textContent = "Compatível: CHIONE (B53C), BOREAS P2-62D (B53A), ATLAS (B538), BOREAS M2-51D (B554)";
      }
    }
    if (statusBox && st.statusMessage) {
      statusBox.textContent = st.statusMessage;
    }
  }

  function emitGamdiasConfig() {
    post("gamdias:update", {
      enabled: $("chkGamdiasEnabled").checked,
      sensorSource: $("selGamdiasSensor").value,
      alarmTempC: parseInt($("rngGamdiasAlarm").value, 10) || 90,
      keepActiveInGameMode: $("chkGamdiasKeepGameMode").checked
    });
  }

  ["chkGamdiasEnabled", "selGamdiasSensor", "chkGamdiasKeepGameMode"].forEach((id) => {
    if ($(id)) $(id).addEventListener("change", emitGamdiasConfig);
  });
  if ($("rngGamdiasAlarm")) {
    $("rngGamdiasAlarm").addEventListener("input", () => {
      if ($("lblGamdiasAlarm")) $("lblGamdiasAlarm").textContent = `${$("rngGamdiasAlarm").value} °C`;
      emitGamdiasConfig();
    });
  }
  if ($("btnGamdiasReconnect")) {
    $("btnGamdiasReconnect").addEventListener("click", () => post("gamdias:reconnect"));
  }

  post("ready");
})();
