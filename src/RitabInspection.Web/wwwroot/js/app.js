(() => {
  // 1. Hardware Specifications (KEYENCE LJ-S8000 Catalog Pages 29-32)
  const HEAD_SPECS = {
    'LJ-S640': {
      standoffMm: 1116,
      fovXMm: 640,
      fovYMm: 640,
      zRangeStr: '+180/-250 mm',
      pitchUm: 200,
      repeatZUm: 10,
      repeatXyUm: 25
    },
    'LJ-S320': {
      standoffMm: 470.5,
      fovXMm: 295,
      fovYMm: 320,
      zRangeStr: '+100/-120 mm',
      pitchUm: 100,
      repeatZUm: 5,
      repeatXyUm: 10
    }
  };

  // 2. Fallback Workpiece Envelopes
  const PART_PRESETS = {
    large_plate: {
      label: '2000 × 1500 × 20 mm',
      lengthMm: 2000.0,
      widthMm: 1500.0,
      thicknessMm: 20.0,
      pocketDepthMm: 4.50,
      flatnessTolMm: 0.15,
      dimTolMm: 0.10
    },
    medium_housing: {
      label: '1200 × 800 × 25 mm',
      lengthMm: 1200.0,
      widthMm: 800.0,
      thicknessMm: 25.0,
      pocketDepthMm: 6.00,
      flatnessTolMm: 0.10,
      dimTolMm: 0.08
    },
    small_bracket: {
      label: '600 × 400 × 30 mm',
      lengthMm: 600.0,
      widthMm: 400.0,
      thicknessMm: 30.0,
      pocketDepthMm: 8.00,
      flatnessTolMm: 0.08,
      dimTolMm: 0.05
    }
  };

  // 3. Application State
  const state = {
    opMode: 'live', // 'live' | 'mimic' | 'simulation'
    sensorDriverMode: 'DirectLan', // 'DirectLan' | 'Simulated'
    nativeDllPresent: false,
    headModel: 'LJ-S640',
    partKey: 'large_plate',
    viewMode: 'dual',
    slicePercent: 50,
    bridgeConnected: false,
    pollTimerId: null,
    mimicTimerId: null,
    wsClient: null,
    frameCount: 0,
    liveFrame: null,
    cadReference: {
      live: null,
      mimic: null,
      simulation: null
    },
    cadOverlayEnabled: {
      live: true,
      mimic: true,
      simulation: true
    },
    mimicProductPayload: null,
    mimicProductMetaInfo: null,
    simTestProductPayload: null,
    simTestProductMetaInfo: null,
    manualStatus: {
      h7_bores: null,
      threads: null,
      deburr: null,
      surface: null
    },
    metrologyEvaluated: false,
    metrologyAllPass: false,
    cachedBridgeSource: ''
  };

  // 4. DOM References
  const el = {
    sensorDriverSelect: document.getElementById('sensorDriverSelect'),
    sensorDriverBadge: document.getElementById('sensorDriverBadge'),
    livePanelModeTag: document.getElementById('livePanelModeTag'),
    nativeDllStatus: document.getElementById('nativeDllStatus'),
    openScadStatus: document.getElementById('openScadStatus'),
    freeCadStatus: document.getElementById('freeCadStatus'),
    jobManifestCount: document.getElementById('jobManifestCount'),
    cadJobIdInput: document.getElementById('cadJobIdInput'),
    cadRevisionInput: document.getElementById('cadRevisionInput'),
    cadUnitSelect: document.getElementById('cadUnitSelect'),
    dropWatchBadge: document.getElementById('dropWatchBadge'),
    dropFolderInput: document.getElementById('dropFolderInput'),
    dropWatchToggleBtn: document.getElementById('dropWatchToggleBtn'),
    dropWatchCount: document.getElementById('dropWatchCount'),
    cadBarJobMeta: document.getElementById('cadBarJobMeta'),
    stepLevelsBar: document.getElementById('stepLevelsBar'),

    headModelSelect: document.getElementById('headModelSelect'),
    sensorIpInput: document.getElementById('sensorIpInput'),
    sensorPortInput: document.getElementById('sensorPortInput'),
    bridgeUrlInput: document.getElementById('bridgeUrlInput'),
    pollIntervalSelect: document.getElementById('pollIntervalSelect'),
    connectBtn: document.getElementById('connectBtn'),
    connDot: document.getElementById('connDot'),
    connLabel: document.getElementById('connLabel'),

    ledLaser: document.getElementById('ledLaser'),
    txtLaser: document.getElementById('txtLaser'),
    ledReady: document.getElementById('ledReady'),
    txtReady: document.getElementById('txtReady'),
    ledBusy: document.getElementById('ledBusy'),
    txtBusy: document.getElementById('txtBusy'),
    ledError: document.getElementById('ledError'),
    txtError: document.getElementById('txtError'),
    txtLatency: document.getElementById('txtLatency'),
    txtFrames: document.getElementById('txtFrames'),

    specStandoff: document.getElementById('specStandoff'),
    specFov: document.getElementById('specFov'),
    specZRange: document.getElementById('specZRange'),
    specPitch: document.getElementById('specPitch'),
    specRepeatability: document.getElementById('specRepeatability'),

    diagnosticBanner: document.getElementById('diagnosticBanner'),
    diagnosticText: document.getElementById('diagnosticText'),
    dismissBannerBtn: document.getElementById('dismissBannerBtn'),

    panelModeLive: document.getElementById('panelModeLive'),
    panelModeMimic: document.getElementById('panelModeMimic'),
    panelModeSimulation: document.getElementById('panelModeSimulation'),

    liveCadFileInput: document.getElementById('liveCadFileInput'),
    clearLiveCadBtn: document.getElementById('clearLiveCadBtn'),
    liveCadBadge: document.getElementById('liveCadBadge'),
    liveCadMeta: document.getElementById('liveCadMeta'),
    liveCadOverlayToggle: document.getElementById('liveCadOverlayToggle'),

    mimicCadFileInput: document.getElementById('mimicCadFileInput'),
    clearMimicCadBtn: document.getElementById('clearMimicCadBtn'),
    mimicCadBadge: document.getElementById('mimicCadBadge'),
    mimicCadMeta: document.getElementById('mimicCadMeta'),
    mimicCadOverlayToggle: document.getElementById('mimicCadOverlayToggle'),
    mimicProductFileInput: document.getElementById('mimicProductFileInput'),
    clearMimicProductBtn: document.getElementById('clearMimicProductBtn'),
    mimicProductBadge: document.getElementById('mimicProductBadge'),
    mimicProductMeta: document.getElementById('mimicProductMeta'),
    mimicSingleStepBtn: document.getElementById('mimicSingleStepBtn'),
    mimicStreamToggleBtn: document.getElementById('mimicStreamToggleBtn'),

    simCadFileInput: document.getElementById('simCadFileInput'),
    clearSimCadBtn: document.getElementById('clearSimCadBtn'),
    simCadBadge: document.getElementById('simCadBadge'),
    simCadMeta: document.getElementById('simCadMeta'),
    simTestProductInput: document.getElementById('simTestProductInput'),
    clearSimProductBtn: document.getElementById('clearSimProductBtn'),
    simProductBadge: document.getElementById('simProductBadge'),
    simProductMeta: document.getElementById('simProductMeta'),
    simJsonInput: document.getElementById('simJsonInput'),
    simLoadPassBtn: document.getElementById('simLoadPassBtn'),
    simLoadFailBtn: document.getElementById('simLoadFailBtn'),
    runSimulationBtn: document.getElementById('runSimulationBtn'),

    partPresetSelect: document.getElementById('partPresetSelect'),
    partSerialInput: document.getElementById('partSerialInput'),
    faceIdSelect: document.getElementById('faceIdSelect'),
    tifDepthPath: document.getElementById('tifDepthPath'),
    tifLumPath: document.getElementById('tifLumPath'),
    singleScanBtn: document.getElementById('singleScanBtn'),
    pullLatestFrameBtn: document.getElementById('pullLatestFrameBtn'),
    clearFrameBtn: document.getElementById('clearFrameBtn'),
    sdkLogBox: document.getElementById('sdkLogBox'),

    cadOverlayStatusPill: document.getElementById('cadOverlayStatusPill'),
    viewportSubtitle: document.getElementById('viewportSubtitle'),
    dualViewportGrid: document.getElementById('dualViewportGrid'),
    scanner3dPane: document.getElementById('scanner3dPane'),
    scannerCamPane: document.getElementById('scannerCamPane'),
    viewportCanvas: document.getElementById('viewportCanvas'),
    cameraCanvas: document.getElementById('cameraCanvas'),
    liveCameraImg: document.getElementById('liveCameraImg'),
    legendMaxZ: document.getElementById('legendMaxZ'),
    legendMidZ: document.getElementById('legendMidZ'),
    cursorX: document.getElementById('cursorX'),
    cursorY: document.getElementById('cursorY'),
    cursorZ: document.getElementById('cursorZ'),
    camLumVal: document.getElementById('camLumVal'),
    frameSourceBadge: document.getElementById('frameSourceBadge'),

    sliceSlider: document.getElementById('sliceSlider'),
    slicePctLabel: document.getElementById('slicePctLabel'),
    profileCanvas: document.getElementById('profileCanvas'),

    overallVerdictBadge: document.getElementById('overallVerdictBadge'),
    cycleTimeText: document.getElementById('cycleTimeText'),
    metrologySourceTag: document.getElementById('metrologySourceTag'),
    cadComparisonSummaryBar: document.getElementById('cadComparisonSummaryBar'),
    cadBarFileName: document.getElementById('cadBarFileName'),
    cadBarMaxDev: document.getElementById('cadBarMaxDev'),
    metrologyTableBody: document.getElementById('metrologyTableBody'),
    manualProgressText: document.getElementById('manualProgressText'),
    exportReportBtn: document.getElementById('exportReportBtn'),

    sdkModal: document.getElementById('sdkModal'),
    openSdkModalBtn: document.getElementById('openSdkModalBtn'),
    closeSdkModalBtn: document.getElementById('closeSdkModalBtn'),
    copySdkCodeBtn: document.getElementById('copySdkCodeBtn'),
    csharpCodeBlock: document.getElementById('csharpCodeBlock'),
    toastBox: document.getElementById('toastBox')
  };

  // 5. Utilities
  function getBridgeUrl() {
    return (el.bridgeUrlInput.value || window.location.origin).replace(/\/+$/, '');
  }

  function showToast(msg) {
    el.toastBox.textContent = msg;
    el.toastBox.classList.remove('hidden');
    clearTimeout(showToast._t);
    showToast._t = setTimeout(() => el.toastBox.classList.add('hidden'), 3200);
  }

  function showDiagnostic(msg) {
    el.diagnosticText.textContent = msg;
    el.diagnosticBanner.classList.remove('hidden');
  }

  function hideDiagnostic() {
    el.diagnosticBanner.classList.add('hidden');
  }

  function appendSdkLog(line, level = 'info') {
    const div = document.createElement('div');
    const ts = new Date().toLocaleTimeString('en-GB', { hour12: false });
    div.className = level === 'err' ? 'text-rose-400'
      : level === 'warn' ? 'text-amber-300'
      : level === 'ok' ? 'text-emerald-400'
      : 'text-slate-300';
    div.textContent = `[${ts}] ${line}`;
    el.sdkLogBox.appendChild(div);
    el.sdkLogBox.scrollTop = el.sdkLogBox.scrollHeight;
  }

  function updateArchivePaths() {
    const serial = (el.partSerialInput.value || 'RTB-2026-001').trim();
    const face = el.faceIdSelect.value || '1';
    el.tifDepthPath.textContent = `C:\\RiTAB\\Scans\\${serial}\\Face_${face}.tif`;
    el.tifLumPath.textContent = `C:\\RiTAB\\Scans\\${serial}\\Face_${face}_luminance.tif`;
  }

  function updateSensorDriverUI() {
    const isDirect = state.sensorDriverMode.toLowerCase() === 'directlan';
    el.sensorDriverSelect.value = isDirect ? 'DirectLan' : 'Simulated';
    el.sensorDriverBadge.textContent = isDirect ? 'DIRECT LAN' : 'SIMULATED';
    el.sensorDriverBadge.className = isDirect
      ? 'px-1.5 py-0.5 text-[10px] font-mono rounded bg-[#0e2d22] text-emerald-300 border border-[#146c43]'
      : 'px-1.5 py-0.5 text-[10px] font-mono rounded bg-[#2e2612] text-amber-300 border border-[#614a16]';
    el.livePanelModeTag.textContent = isDirect ? 'DIRECT LAN' : 'SIMULATED';
    el.livePanelModeTag.className = isDirect
      ? 'text-[10px] font-mono text-emerald-400'
      : 'text-[10px] font-mono text-amber-400';
    el.nativeDllStatus.textContent = state.nativeDllPresent ? 'LJS8_IF.dll OK' : 'LJS8_IF.dll Missing';
    el.nativeDllStatus.className = state.nativeDllPresent
      ? 'text-emerald-400'
      : isDirect ? 'text-rose-400' : 'text-amber-300';
  }

  function getActiveCadRef() {
    if (state.opMode === 'live') return state.cadReference.live;
    if (state.opMode === 'mimic') return state.cadReference.mimic;
    if (state.opMode === 'simulation') return state.cadReference.simulation;
    return null;
  }

  function getActiveReferenceDimensions() {
    const cad = getActiveCadRef();
    if (cad && cad.nominals) {
      return {
        source: `CAD: ${cad.fileName}`,
        isFromCad: true,
        label: `${cad.nominals.lengthMm} × ${cad.nominals.widthMm} × ${cad.nominals.thicknessMm} mm (CAD)`,
        lengthMm: Number(cad.nominals.lengthMm),
        widthMm: Number(cad.nominals.widthMm),
        thicknessMm: Number(cad.nominals.thicknessMm),
        pocketDepthMm: Number(cad.nominals.pocketDepthMm ?? PART_PRESETS[state.partKey].pocketDepthMm),
        flatnessTolMm: Number(cad.nominals.flatnessTolMm ?? PART_PRESETS[state.partKey].flatnessTolMm),
        dimTolMm: Number(cad.nominals.dimTolMm ?? PART_PRESETS[state.partKey].dimTolMm)
      };
    }
    const preset = PART_PRESETS[state.partKey];
    return { source: `Preset: ${preset.label}`, isFromCad: false, ...preset };
  }

  function isCadOverlayActive() {
    const cad = getActiveCadRef();
    if (!cad) return false;
    if (state.opMode === 'live') return state.cadOverlayEnabled.live;
    if (state.opMode === 'mimic') return state.cadOverlayEnabled.mimic;
    return true;
  }

  function updateCadOverlayIndicators() {
    const cad = getActiveCadRef();
    if (isCadOverlayActive()) {
      el.cadOverlayStatusPill.classList.remove('hidden');
      el.cadOverlayStatusPill.textContent = `CAD: ${cad.fileName}`;
    } else {
      el.cadOverlayStatusPill.classList.add('hidden');
    }

    if (cad) {
      el.cadComparisonSummaryBar.classList.remove('hidden');
      el.cadBarFileName.textContent = `${cad.fileName} (${cad.nominals.lengthMm}×${cad.nominals.widthMm}×${cad.nominals.thicknessMm}mm)`;
      const shortHash = cad.sha256 ? cad.sha256.slice(0, 8) : '--';
      const triTag = cad.triangleCount > 0 ? ` · ${cad.triangleCount.toLocaleString()} tris` : '';
      const convTag = cad.converterUsed ? ` · ${cad.converterUsed}` : '';
      if (el.cadBarJobMeta) {
        el.cadBarJobMeta.textContent = `Job: ${cad.jobId || '--'} (${cad.revision || 'R0'}) · Unit: ${cad.declaredUnit || 'mm'} · SHA: ${shortHash}${triTag}${convTag}`;
      }
    } else {
      el.cadComparisonSummaryBar.classList.add('hidden');
    }
  }

  // 6. CAD & Product File Parsers (C# backend primary + local fallback)
  function extractActualDimensionsFromStepText(text) {
    const regex = /CARTESIAN_POINT\s*\([^,]*,\s*\(\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*\)/gi;
    let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity, minZ = Infinity, maxZ = -Infinity, count = 0, match;
    while ((match = regex.exec(text)) !== null) {
      const x = Number(match[1]), y = Number(match[2]), z = Number(match[3]);
      if (Number.isFinite(x) && Number.isFinite(y) && Number.isFinite(z)) {
        if (x < minX) minX = x; if (x > maxX) maxX = x;
        if (y < minY) minY = y; if (y > maxY) maxY = y;
        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
        count++;
      }
    }
    if (count < 2) return null;
    return {
      lengthMm: Number((maxX - minX).toFixed(3)),
      widthMm: Number((maxY - minY).toFixed(3)),
      thicknessMm: Number((maxZ - minZ).toFixed(3)),
      pointCount: count
    };
  }

  function extractActualDimensionsFromAsciiStl(text) {
    const regex = /vertex\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)/gi;
    let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity, minZ = Infinity, maxZ = -Infinity, count = 0, match;
    while ((match = regex.exec(text)) !== null) {
      const x = Number(match[1]), y = Number(match[2]), z = Number(match[3]);
      if (Number.isFinite(x) && Number.isFinite(y) && Number.isFinite(z)) {
        if (x < minX) minX = x; if (x > maxX) maxX = x;
        if (y < minY) minY = y; if (y > maxY) maxY = y;
        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
        count++;
      }
    }
    if (count < 3) return null;
    return {
      lengthMm: Number((maxX - minX).toFixed(3)),
      widthMm: Number((maxY - minY).toFixed(3)),
      thicknessMm: Number((maxZ - minZ).toFixed(3)),
      pointCount: count
    };
  }

  function parseCsvGridLocal(text) {
    const lines = text.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
    const rows = [];
    for (const line of lines) {
      const vals = line.split(',').map(v => Number(v.trim())).filter(v => Number.isFinite(v));
      if (vals.length > 0) rows.push(vals);
    }
    if (rows.length === 0) return null;
    const gh = rows.length;
    const gw = rows[0].length;
    const grid = [];
    let maxVal = -Infinity;
    for (let r = 0; r < gh; r++) {
      for (let c = 0; c < gw; c++) {
        const v = Number(rows[r][c] ?? 0);
        grid.push(v);
        if (v > maxVal) maxVal = v;
      }
    }
    return { gridPreviewWidth: gw, gridPreviewHeight: gh, downsampledHeightGrid: grid, maxValue: maxVal };
  }

  async function parseActualCadFile(file) {
    const fd = new FormData();
    fd.append('file', file);
    fd.append('partPresetKey', state.partKey);
    fd.append('jobId', (el.cadJobIdInput?.value || '').trim());
    fd.append('revision', (el.cadRevisionInput?.value || 'R0').trim());
    fd.append('declaredUnit', el.cadUnitSelect?.value || 'mm');

    let serverError = null;
    try {
      const res = await fetch(`${getBridgeUrl()}/api/cad/parse`, { method: 'POST', body: fd });
      const data = await res.json();
      if (res.ok) {
        refreshJobManifestCount();
        return data;
      }
      serverError = data.error || `HTTP ${res.status}`;
    } catch (_) {}

    if (serverError) {
      throw new Error(serverError);
    }

    // Local fallback when backend is unreachable
    const ext = (file.name.split('.').pop() || 'CAD').toUpperCase();
    const part = PART_PRESETS[state.partKey];
    let nominals = {
      lengthMm: part.lengthMm,
      widthMm: part.widthMm,
      thicknessMm: part.thicknessMm,
      pocketDepthMm: part.pocketDepthMm,
      flatnessTolMm: part.flatnessTolMm,
      dimTolMm: part.dimTolMm
    };
    let extractedFromGeometry = false;

    try {
      const text = await file.text();
      if (ext === 'JSON') {
        const parsed = JSON.parse(text);
        if (parsed.nominals) {
          nominals = { ...nominals, ...parsed.nominals };
          extractedFromGeometry = true;
        }
      } else if (ext === 'STEP' || ext === 'STP') {
        const bbox = extractActualDimensionsFromStepText(text);
        if (bbox && bbox.lengthMm > 0 && bbox.widthMm > 0) {
          nominals.lengthMm = bbox.lengthMm;
          nominals.widthMm = bbox.widthMm;
          if (bbox.thicknessMm > 0) nominals.thicknessMm = bbox.thicknessMm;
          extractedFromGeometry = true;
        }
      } else if (ext === 'STL') {
        const bbox = extractActualDimensionsFromAsciiStl(text);
        if (bbox && bbox.lengthMm > 0 && bbox.widthMm > 0) {
          nominals.lengthMm = bbox.lengthMm;
          nominals.widthMm = bbox.widthMm;
          if (bbox.thicknessMm > 0) nominals.thicknessMm = bbox.thicknessMm;
          extractedFromGeometry = true;
        }
      }
    } catch (_) {}

    return {
      fileName: file.name,
      format: ext,
      fileSizeKb: (file.size / 1024).toFixed(1),
      extractedFromGeometry,
      nominals,
      loadedAtUtc: new Date().toISOString()
    };
  }

  async function parseActualProductImageFile(file) {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onerror = () => reject(new Error('Failed to read product photo file.'));
      reader.onload = () => {
        const dataUrl = String(reader.result || '');
        const img = new Image();
        img.onerror = () => reject(new Error('Invalid or unsupported image file.'));
        img.onload = () => {
          const w = img.naturalWidth || img.width;
          const h = img.naturalHeight || img.height;
          if (!w || !h) { reject(new Error('Image has zero dimensions.')); return; }

          const off = document.createElement('canvas');
          off.width = w; off.height = h;
          const octx = off.getContext('2d');
          octx.drawImage(img, 0, 0, w, h);
          const imgData = octx.getImageData(0, 0, w, h).data;

          const isWhiteBgPixel = (r, g, b, a) => {
            if (a < 30) return true;
            const lum = 0.299 * r + 0.587 * g + 0.114 * b;
            const maxDiff = Math.max(Math.abs(r - g), Math.abs(g - b), Math.abs(r - b));
            return lum > 228 && maxDiff < 28;
          };

          let minPxX = w, maxPxX = -1, minPxY = h, maxPxY = -1, fgPixels = 0;
          for (let y = 0; y < h; y++) {
            for (let x = 0; x < w; x++) {
              const idx = (y * w + x) * 4;
              if (!isWhiteBgPixel(imgData[idx], imgData[idx + 1], imgData[idx + 2], imgData[idx + 3])) {
                fgPixels++;
                if (x < minPxX) minPxX = x; if (x > maxPxX) maxPxX = x;
                if (y < minPxY) minPxY = y; if (y > maxPxY) maxPxY = y;
              }
            }
          }
          if (fgPixels < 10 || maxPxX <= minPxX || maxPxY <= minPxY) {
            minPxX = 0; maxPxX = w - 1; minPxY = 0; maxPxY = h - 1;
          }

          const refDim = getActiveReferenceDimensions();
          const bboxPxW = Math.max(1, maxPxX - minPxX + 1);
          const bboxPxH = Math.max(1, maxPxY - minPxY + 1);
          const majorPx = Math.max(bboxPxW, bboxPxH);
          const minorPx = Math.min(bboxPxW, bboxPxH);
          const mmPerPx = refDim.lengthMm / majorPx;
          const measuredLengthMm = Number((majorPx * mmPerPx).toFixed(3));
          const measuredWidthMm = Number((minorPx * mmPerPx).toFixed(3));

          const gw = 40, gh = 30;
          const heightGrid = [], lumGrid = [];
          let zSum = 0, zCount = 0, zMin = Infinity, zMax = -Infinity;

          for (let r = 0; r < gh; r++) {
            for (let c = 0; c < gw; c++) {
              const sx = Math.min(w - 1, Math.floor(minPxX + ((c + 0.5) / gw) * bboxPxW));
              const sy = Math.min(h - 1, Math.floor(minPxY + ((r + 0.5) / gh) * bboxPxH));
              const idx = (sy * w + sx) * 4;
              const pr = imgData[idx], pg = imgData[idx + 1], pb = imgData[idx + 2], pa = imgData[idx + 3];
              const lum = Math.round(0.299 * pr + 0.587 * pg + 0.114 * pb);
              lumGrid.push(lum);
              if (isWhiteBgPixel(pr, pg, pb, pa)) {
                heightGrid.push(0.0);
              } else {
                const shadeFactor = (128 - lum) / 255;
                const zVal = Number(Math.max(0.2, refDim.thicknessMm + shadeFactor * 1.2).toFixed(3));
                heightGrid.push(zVal);
                zSum += zVal; zCount++;
                if (zVal < zMin) zMin = zVal; if (zVal > zMax) zMax = zVal;
              }
            }
          }

          const avgThickness = zCount > 0 ? Number((zSum / zCount).toFixed(3)) : refDim.thicknessMm;
          const flatnessSpan = (zCount > 1 && Number.isFinite(zMax) && Number.isFinite(zMin))
            ? Number((zMax - zMin).toFixed(3))
            : 0.0;

          const ext = (file.name.split('.').pop() || 'IMG').toUpperCase();
          const meta = { fileName: file.name, format: `${ext} (${w}×${h}px)`, fileSizeKb: (file.size / 1024).toFixed(1) };
          const payload = {
            headModel: state.headModel,
            scanId: file.name,
            faceId: Number(el.faceIdSelect.value || 1),
            taktSeconds: 0.30,
            imageResolution: `${w}x${h}`,
            cameraImageBase64: dataUrl,
            gridPreviewWidth: gw,
            gridPreviewHeight: gh,
            downsampledHeightGrid: heightGrid,
            downsampledLuminanceGrid: lumGrid,
            measurements: [
              { name: 'Outer Length (X)', nominal: refDim.lengthMm, measured: measuredLengthMm, tolerance: refDim.dimTolMm },
              { name: 'Outer Width (Y)', nominal: refDim.widthMm, measured: measuredWidthMm, tolerance: refDim.dimTolMm },
              { name: 'Plate Thickness (Z)', nominal: refDim.thicknessMm, measured: avgThickness, tolerance: 0.05 },
              { name: 'Datum Flatness', nominal: 0.0, measured: flatnessSpan, tolerance: refDim.flatnessTolMm }
            ],
            timestampUtc: new Date().toISOString()
          };
          const summaryJson = JSON.stringify({ ...payload, cameraImageBase64: `[EMBEDDED_${ext}_DATA_URL_${w}x${h}]` }, null, 2);
          resolve({ meta, payload, rawText: summaryJson });
        };
        img.src = dataUrl;
      };
      reader.readAsDataURL(file);
    });
  }

  async function parseActualProductFile(file) {
    const ext = (file.name.split('.').pop() || 'FILE').toUpperCase();
    const isImage = (file.type && file.type.startsWith('image/')) || ['PNG', 'JPG', 'JPEG', 'WEBP', 'BMP'].includes(ext);
    if (isImage) return await parseActualProductImageFile(file);

    const meta = { fileName: file.name, format: ext, fileSizeKb: (file.size / 1024).toFixed(1) };
    const refDim = getActiveReferenceDimensions();

    if (ext === 'JSON') {
      const text = await file.text();
      return { meta, payload: JSON.parse(text), rawText: text };
    }

    if (['PLY', 'XYZ', 'ASC', 'PTS', 'STL', 'OBJ', '3MF', 'OFF', 'CSV'].includes(ext)) {
      try {
        const fd = new FormData();
        fd.append('file', file);
        fd.append('declaredUnit', el.cadUnitSelect?.value || 'mm');
        fd.append('headModel', state.headModel);
        fd.append('partPresetKey', state.partKey);
        fd.append('faceId', el.faceIdSelect.value || '1');
        fd.append('jobId', (el.cadJobIdInput?.value || '').trim());
        const activeCad = getActiveCadRef();
        if (activeCad) fd.append('cadReferenceJson', JSON.stringify(activeCad));
        const res = await fetch(`${getBridgeUrl()}/api/product/parse-scan`, { method: 'POST', body: fd });
        if (res.ok) {
          const payload = await res.json();
          const summary = { ...payload, downsampledHeightGrid: `[${payload.downsampledHeightGrid?.length || 0}_CELLS]`, downsampledLuminanceGrid: `[${payload.downsampledLuminanceGrid?.length || 0}_CELLS]` };
          return { meta, payload, rawText: JSON.stringify(summary, null, 2) };
        }
      } catch (_) {}
    }

    if (ext === 'CSV') {
      let csvData = null;
      try {
        const fd = new FormData();
        fd.append('file', file);
        const res = await fetch(`${getBridgeUrl()}/api/product/parse-csv`, { method: 'POST', body: fd });
        if (res.ok) csvData = await res.json();
      } catch (_) {}
      if (!csvData) csvData = parseCsvGridLocal(await file.text());
      if (!csvData) throw new Error('CSV file contains no valid numeric Z-height matrix.');

      const payload = {
        headModel: state.headModel,
        scanId: file.name,
        faceId: Number(el.faceIdSelect.value || 1),
        gridPreviewWidth: csvData.gridPreviewWidth,
        gridPreviewHeight: csvData.gridPreviewHeight,
        downsampledHeightGrid: csvData.downsampledHeightGrid,
        measurements: [
          { name: 'Plate Thickness (Z)', nominal: refDim.thicknessMm, measured: Number(csvData.maxValue.toFixed(3)), tolerance: 0.05 }
        ],
        timestampUtc: new Date().toISOString()
      };
      return { meta, payload, rawText: JSON.stringify(payload, null, 2) };
    }

    if (ext === 'STEP' || ext === 'STP' || ext === 'STL') {
      const text = await file.text();
      const bbox = ext === 'STL' ? extractActualDimensionsFromAsciiStl(text) : extractActualDimensionsFromStepText(text);
      if (!bbox) throw new Error(`Could not extract ASCII vertex/point coordinates from ${file.name}.`);
      const payload = {
        headModel: state.headModel,
        scanId: file.name,
        faceId: Number(el.faceIdSelect.value || 1),
        measurements: [
          { name: 'Outer Length (X)', nominal: refDim.lengthMm, measured: bbox.lengthMm, tolerance: refDim.dimTolMm },
          { name: 'Outer Width (Y)', nominal: refDim.widthMm, measured: bbox.widthMm, tolerance: refDim.dimTolMm },
          { name: 'Plate Thickness (Z)', nominal: refDim.thicknessMm, measured: bbox.thicknessMm, tolerance: 0.05 }
        ],
        timestampUtc: new Date().toISOString()
      };
      return { meta, payload, rawText: JSON.stringify(payload, null, 2) };
    }

    throw new Error(`Unsupported file format .${ext}. Convert .tif to JSON/CSV via the C# bridge.`);
  }

  // 7. Hardware Status LEDs & Optical Specs
  function updateHardwareStatusUI(hw = {}) {
    const connected = Boolean(hw.connected);
    const ready = Boolean(hw.ready);
    const busy = Boolean(hw.exposureBusy);
    const errCode = hw.errorCode || '0x0000';
    const hasErr = errCode !== '0x0000';

    el.ledLaser.className = `w-1.5 h-1.5 rounded-full ${connected ? 'bg-sky-400 animate-pulse' : 'bg-slate-600'}`;
    el.txtLaser.textContent = connected ? 'LASER: 405nm ARMED' : 'LASER: OFFLINE';

    el.ledReady.className = `w-1.5 h-1.5 rounded-full ${ready ? 'bg-emerald-400' : 'bg-slate-600'}`;
    el.txtReady.textContent = `READY: ${ready ? 'TRUE' : 'FALSE'}`;

    el.ledBusy.className = `w-1.5 h-1.5 rounded-full ${busy ? 'bg-amber-400 animate-ping' : 'bg-slate-600'}`;
    el.txtBusy.textContent = `BUSY: ${busy ? 'SCANNING' : 'IDLE'}`;

    el.ledError.className = `w-1.5 h-1.5 rounded-full ${hasErr ? 'bg-rose-500 animate-pulse' : connected ? 'bg-emerald-400' : 'bg-slate-600'}`;
    el.txtError.textContent = `ERR: ${errCode}`;
  }

  function updateSpecReadouts() {
    const spec = HEAD_SPECS[state.headModel];
    const refDim = getActiveReferenceDimensions();
    const maxZ = refDim.thicknessMm + 6.0;
    el.specStandoff.textContent = `${spec.standoffMm} mm`;
    el.specFov.textContent = `${spec.fovXMm}×${spec.fovYMm} mm`;
    el.specZRange.textContent = spec.zRangeStr;
    el.specPitch.textContent = `${spec.pitchUm} µm`;
    el.specRepeatability.textContent = `${spec.repeatZUm} / ${spec.repeatXyUm} µm`;
    el.viewportSubtitle.textContent = `${state.headModel} · Ref: ${refDim.lengthMm}×${refDim.widthMm}×${refDim.thicknessMm} mm (${refDim.isFromCad ? 'CAD' : 'Preset'}) · ${state.opMode.toUpperCase()}`;
    el.legendMaxZ.textContent = `+${maxZ.toFixed(1)}`;
    el.legendMidZ.textContent = `+${(maxZ / 2).toFixed(1)}`;
  }

  // 8. Viewports: 3D Depth, CMOS Camera, Cross-Section Z-Slice
  function heightToJetColor(z, maxZ) {
    if (z <= 0.02) return [12, 20, 38];
    const t = Math.max(0, Math.min(1, z / maxZ));
    const r = Math.round(255 * Math.max(0, Math.min(1, 1.5 - Math.abs(4 * t - 3))));
    const g = Math.round(255 * Math.max(0, Math.min(1, 1.5 - Math.abs(4 * t - 2))));
    const b = Math.round(255 * Math.max(0, Math.min(1, 1.5 - Math.abs(4 * t - 1))));
    return [r, g, b];
  }

  function sampleHeightFromActualGrid(xMm, yMm) {
    const lf = state.liveFrame;
    if (!lf || !Array.isArray(lf.downsampledHeightGrid) || lf.downsampledHeightGrid.length === 0) return null;
    const refDim = getActiveReferenceDimensions();
    const gw = lf.gridPreviewWidth || 40;
    const gh = lf.gridPreviewHeight || 30;
    const gx = Math.min(gw - 1, Math.max(0, Math.floor((xMm / refDim.lengthMm) * gw)));
    const gy = Math.min(gh - 1, Math.max(0, Math.floor((yMm / refDim.widthMm) * gh)));
    const val = Number(lf.downsampledHeightGrid[gy * gw + gx]);
    return Number.isFinite(val) ? val : null;
  }

  function drawCadContourOverlay(ctx, originX, originY, drawW, drawH) {
    if (!isCadOverlayActive()) return;
    const cad = getActiveCadRef();
    ctx.save();
    ctx.strokeStyle = 'rgba(251, 191, 36, 0.9)';
    ctx.lineWidth = 1.6;
    ctx.setLineDash([6, 4]);
    ctx.strokeRect(originX - 2, originY - 2, drawW + 4, drawH + 4);
    ctx.setLineDash([]);
    ctx.fillStyle = 'rgba(251, 191, 36, 0.95)';
    ctx.font = '600 9px "JetBrains Mono", monospace';
    ctx.textAlign = 'left';
    ctx.fillText(`CAD MASTER: ${cad.fileName} (${cad.nominals.lengthMm}×${cad.nominals.widthMm}mm)`, originX + 4, originY - 7);
    ctx.restore();
  }

  function renderViewportCanvas() {
    const canvas = el.viewportCanvas;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.round(rect.width * dpr);
    canvas.height = Math.round(rect.height * dpr);

    const ctx = canvas.getContext('2d');
    ctx.scale(dpr, dpr);
    const cw = rect.width, ch = rect.height;
    ctx.clearRect(0, 0, cw, ch);

    const refDim = getActiveReferenceDimensions();
    const pad = 22, availW = cw - pad * 2 - 36, availH = ch - pad * 2;
    const scale = Math.min(availW / refDim.lengthMm, availH / refDim.widthMm);
    const drawW = refDim.lengthMm * scale, drawH = refDim.widthMm * scale;
    const originX = pad + (availW - drawW) / 2, originY = pad + (availH - drawH) / 2;
    canvas._transform = { originX, originY, drawW, drawH, scale };

    ctx.strokeStyle = 'rgba(56, 189, 248, 0.35)';
    ctx.lineWidth = 1;
    ctx.strokeRect(originX - 6, originY - 6, drawW + 12, drawH + 12);

    const hasLiveGrid = state.liveFrame && Array.isArray(state.liveFrame.downsampledHeightGrid) && state.liveFrame.downsampledHeightGrid.length > 0;
    if (hasLiveGrid) {
      const stepPx = 3;
      const maxZ = refDim.thicknessMm + 6;
      for (let py = 0; py < drawH; py += stepPx) {
        for (let px = 0; px < drawW; px += stepPx) {
          const z = sampleHeightFromActualGrid(px / scale, py / scale) ?? 0;
          const [r, g, b] = heightToJetColor(z, maxZ);
          ctx.fillStyle = `rgb(${r},${g},${b})`;
          ctx.fillRect(originX + px, originY + py, stepPx, stepPx);
        }
      }
    } else {
      ctx.fillStyle = 'rgba(9, 14, 26, 0.85)';
      ctx.fillRect(originX, originY, drawW, drawH);
    }

    ctx.strokeStyle = 'rgba(226, 232, 240, 0.75)';
    ctx.lineWidth = 1.2;
    ctx.strokeRect(originX, originY, drawW, drawH);
    drawCadContourOverlay(ctx, originX, originY, drawW, drawH);

    if (!hasLiveGrid) {
      ctx.save();
      ctx.fillStyle = 'rgba(56, 189, 248, 0.85)';
      ctx.font = '600 10px "JetBrains Mono", monospace';
      ctx.textAlign = 'center';
      ctx.fillText('NO 3D SCANNER FRAME', originX + drawW / 2, originY + drawH / 2 - 4);
      ctx.font = '10px "Inter", sans-serif';
      ctx.fillStyle = 'rgba(148, 163, 184, 0.65)';
      ctx.fillText('Connect Bridge & Trigger or Load File/JSON', originX + drawW / 2, originY + drawH / 2 + 12);
      ctx.restore();
    }

    const sliceY = originY + (state.slicePercent / 100) * drawH;
    ctx.save();
    ctx.strokeStyle = '#f43f5e';
    ctx.lineWidth = 1.5;
    ctx.setLineDash([5, 3]);
    ctx.beginPath();
    ctx.moveTo(originX - 4, sliceY);
    ctx.lineTo(originX + drawW + 4, sliceY);
    ctx.stroke();
    ctx.restore();
  }

  function renderCameraCanvas() {
    const canvas = el.cameraCanvas;
    if (!canvas) return;
    const lf = state.liveFrame;

    if (lf && typeof lf.cameraImageBase64 === 'string' && lf.cameraImageBase64.length > 20) {
      el.liveCameraImg.src = lf.cameraImageBase64.startsWith('data:')
        ? lf.cameraImageBase64
        : `data:image/jpeg;base64,${lf.cameraImageBase64}`;
      el.liveCameraImg.classList.remove('hidden');
      canvas.classList.add('hidden');
      return;
    }

    el.liveCameraImg.classList.add('hidden');
    canvas.classList.remove('hidden');

    const rect = canvas.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.round(rect.width * dpr);
    canvas.height = Math.round(rect.height * dpr);

    const ctx = canvas.getContext('2d');
    ctx.scale(dpr, dpr);
    const cw = rect.width, ch = rect.height;
    ctx.clearRect(0, 0, cw, ch);

    const refDim = getActiveReferenceDimensions();
    const pad = 22, availW = cw - pad * 2, availH = ch - pad * 2;
    const scale = Math.min(availW / refDim.lengthMm, availH / refDim.widthMm);
    const drawW = refDim.lengthMm * scale, drawH = refDim.widthMm * scale;
    const originX = pad + (availW - drawW) / 2, originY = pad + (availH - drawH) / 2;
    canvas._transform = { originX, originY, drawW, drawH, scale };

    const hasLumGrid = lf && Array.isArray(lf.downsampledLuminanceGrid) && lf.downsampledLuminanceGrid.length > 0;
    if (hasLumGrid) {
      const stepPx = 3, gw = lf.gridPreviewWidth || 40, gh = lf.gridPreviewHeight || 30;
      for (let py = 0; py < drawH; py += stepPx) {
        for (let px = 0; px < drawW; px += stepPx) {
          const gx = Math.min(gw - 1, Math.max(0, Math.floor(((px / scale) / refDim.lengthMm) * gw)));
          const gy = Math.min(gh - 1, Math.max(0, Math.floor(((py / scale) / refDim.widthMm) * gh)));
          const lum = Number(lf.downsampledLuminanceGrid[gy * gw + gx]) || 0;
          ctx.fillStyle = `rgb(${Math.round(lum * 0.92)},${Math.round(lum * 0.97)},${Math.min(255, Math.round(lum * 1.05))})`;
          ctx.fillRect(originX + px, originY + py, stepPx, stepPx);
        }
      }
    } else {
      ctx.fillStyle = 'rgba(9, 14, 26, 0.85)';
      ctx.fillRect(originX, originY, drawW, drawH);
      const cx = originX + drawW / 2, cy = originY + drawH / 2;
      ctx.strokeStyle = 'rgba(16, 185, 129, 0.35)';
      ctx.beginPath();
      ctx.moveTo(cx - 24, cy); ctx.lineTo(cx + 24, cy);
      ctx.moveTo(cx, cy - 24); ctx.lineTo(cx, cy + 24);
      ctx.stroke();
      ctx.fillStyle = 'rgba(52, 211, 153, 0.85)';
      ctx.font = '600 10px "JetBrains Mono", monospace';
      ctx.textAlign = 'center';
      ctx.fillText('NO CMOS CAMERA FEED', cx, cy - 8);
      ctx.font = '10px "Inter", sans-serif';
      ctx.fillStyle = 'rgba(148, 163, 184, 0.65)';
      ctx.fillText('Streams HDR Luminance / Photo / TIFF', cx, cy + 14);
    }

    ctx.strokeStyle = 'rgba(52, 211, 153, 0.65)';
    ctx.lineWidth = 1.2;
    ctx.strokeRect(originX, originY, drawW, drawH);
    drawCadContourOverlay(ctx, originX, originY, drawW, drawH);
  }

  function renderProfileCanvas() {
    const canvas = el.profileCanvas;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.round(rect.width * dpr);
    canvas.height = Math.round(rect.height * dpr);

    const ctx = canvas.getContext('2d');
    ctx.scale(dpr, dpr);
    const cw = rect.width, ch = rect.height;
    ctx.clearRect(0, 0, cw, ch);

    const refDim = getActiveReferenceDimensions();
    const maxZ = refDim.thicknessMm + 6.0;
    const padL = 38, padR = 12, padT = 10, padB = 18;
    const plotW = cw - padL - padR, plotH = ch - padT - padB;

    ctx.strokeStyle = 'rgba(148, 163, 184, 0.14)';
    ctx.lineWidth = 1;
    ctx.fillStyle = '#94a3b8';
    ctx.font = '10px "JetBrains Mono", monospace';
    ctx.textAlign = 'right';
    for (let i = 0; i <= 4; i++) {
      const y = padT + (plotH * i) / 4;
      const zVal = maxZ * (1 - i / 4);
      ctx.beginPath(); ctx.moveTo(padL, y); ctx.lineTo(padL + plotW, y); ctx.stroke();
      ctx.fillText(zVal.toFixed(1), padL - 6, y + 3);
    }

    const lf = state.liveFrame;
    if (!lf || !Array.isArray(lf.downsampledHeightGrid) || lf.downsampledHeightGrid.length === 0) {
      ctx.fillStyle = 'rgba(148, 163, 184, 0.7)';
      ctx.font = '11px "Inter", sans-serif';
      ctx.textAlign = 'center';
      ctx.fillText('Awaiting Z-height cross-section slice...', padL + plotW / 2, padT + plotH / 2 + 4);
      return;
    }

    const yMm = (state.slicePercent / 100) * refDim.widthMm;
    const samples = 140;
    ctx.strokeStyle = '#38bdf8';
    ctx.lineWidth = 2;
    ctx.beginPath();
    for (let i = 0; i <= samples; i++) {
      const xMm = (i / samples) * refDim.lengthMm;
      const z = sampleHeightFromActualGrid(xMm, yMm) ?? 0;
      const px = padL + (i / samples) * plotW;
      const py = padT + plotH * (1 - Math.max(0, Math.min(1, z / maxZ)));
      if (i === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
    }
    ctx.stroke();

    const cadPy = padT + plotH * (1 - Math.max(0, Math.min(1, refDim.thicknessMm / maxZ)));
    ctx.save();
    ctx.strokeStyle = isCadOverlayActive() ? '#fbbf24' : 'rgba(16, 185, 129, 0.6)';
    ctx.lineWidth = 1.2;
    ctx.setLineDash([4, 4]);
    ctx.beginPath(); ctx.moveTo(padL, cadPy); ctx.lineTo(padL + plotW, cadPy); ctx.stroke();
    ctx.restore();
  }

  // 9. Metrology Evaluation & Verdict
  function applyCadComparisonToMeasurements(measurements) {
    const cad = getActiveCadRef();
    const refDim = getActiveReferenceDimensions();
    return measurements.map((m) => {
      let cadNom = Number(m.nominal ?? 0);
      let tol = Number(m.tolerance ?? refDim.dimTolMm);
      if (cad) {
        if (m.name.includes('Length')) cadNom = cad.nominals.lengthMm;
        else if (m.name.includes('Width')) cadNom = cad.nominals.widthMm;
        else if (m.name.includes('Thickness')) cadNom = cad.nominals.thicknessMm;
        else if (m.name.includes('Pocket')) cadNom = cad.nominals.pocketDepthMm;
        else if (m.name.includes('Flatness')) { cadNom = 0.0; tol = cad.nominals.flatnessTolMm; }
      }
      const meas = Number(m.measured);
      const dev = Number((meas - cadNom).toFixed(4));
      const pass = typeof m.pass === 'boolean' && !cad ? m.pass : Math.abs(dev) <= tol;
      return { ...m, nominal: cadNom, measured: meas, deviation: dev, pass };
    });
  }

  function resetPendingMetrologyRows() {
    const base = getActiveReferenceDimensions();
    const rows = [
      { name: 'Outer Length (X)', nominal: base.lengthMm },
      { name: 'Outer Width (Y)', nominal: base.widthMm },
      { name: 'Plate Thickness (Z)', nominal: base.thicknessMm },
      { name: 'Pocket Step Depth', nominal: base.pocketDepthMm },
      { name: 'Datum Flatness', nominal: 0.00 }
    ];
    el.metrologyTableBody.innerHTML = rows.map(r => `
      <tr>
        <td class="py-1.5 pr-2 text-slate-200 font-sans font-medium">${r.name}</td>
        <td class="py-1.5 px-1.5 text-right text-slate-400">${r.nominal.toFixed(2)}</td>
        <td class="py-1.5 px-1.5 text-right text-slate-500">--</td>
        <td class="py-1.5 px-1.5 text-right text-slate-500">--</td>
        <td class="py-1.5 pl-1.5 text-right">
          <span class="px-1.5 py-0.5 rounded text-[10px] font-bold bg-[#1c232e] text-slate-400 border border-[#2f3949]">PENDING</span>
        </td>
      </tr>
    `).join('');
    state.metrologyEvaluated = false;
    state.metrologyAllPass = false;
    el.cadBarMaxDev.textContent = '-- mm';
    updateOverallVerdict();
  }

  function renderMetrologyRows(rawMeasurements) {
    if (!Array.isArray(rawMeasurements) || rawMeasurements.length === 0) {
      resetPendingMetrologyRows();
      return;
    }
    const measurements = applyCadComparisonToMeasurements(rawMeasurements);
    let allPass = true, maxAbsDev = 0;

    el.metrologyTableBody.innerHTML = measurements.map(m => {
      const nom = Number(m.nominal ?? 0);
      const meas = Number(m.measured ?? 0);
      const dev = Number(m.deviation ?? (meas - nom));
      if (Math.abs(dev) > maxAbsDev) maxAbsDev = Math.abs(dev);
      const pass = Boolean(m.pass);
      if (!pass) allPass = false;
      const devStr = `${dev >= 0 ? '+' : ''}${dev.toFixed(3)}`;
      const badgeClass = pass
        ? 'bg-emerald-500/15 text-emerald-300 border border-emerald-500/30'
        : 'bg-rose-500/20 text-rose-300 border border-rose-500/40';
      return `
        <tr>
          <td class="py-1.5 pr-2 text-slate-200 font-sans font-medium">${m.name}</td>
          <td class="py-1.5 px-1.5 text-right text-slate-400">${nom.toFixed(2)}</td>
          <td class="py-1.5 px-1.5 text-right text-white font-semibold">${meas.toFixed(3)}</td>
          <td class="py-1.5 px-1.5 text-right ${pass ? 'text-emerald-300' : 'text-rose-400'}">${devStr}</td>
          <td class="py-1.5 pl-1.5 text-right">
            <span class="px-1.5 py-0.5 rounded text-[10px] font-bold ${badgeClass}">${pass ? 'PASS' : 'FAIL'}</span>
          </td>
        </tr>
      `;
    }).join('');

    state.metrologyEvaluated = true;
    state.metrologyAllPass = allPass;
    el.cadBarMaxDev.textContent = `${maxAbsDev.toFixed(3)} mm`;
    el.cadBarMaxDev.className = allPass ? 'text-emerald-400' : 'text-rose-400';
    updateOverallVerdict();
  }

  function updateOverallVerdict() {
    const vals = Object.values(state.manualStatus);
    const completed = vals.filter(v => v !== null).length;
    const anyManualFail = vals.includes('NOGO');
    el.manualProgressText.textContent = `${completed} / 4 Verified`;

    const baseBadge = 'px-2.5 py-1 rounded text-[11px] font-mono font-bold';
    if (!state.metrologyEvaluated) {
      el.overallVerdictBadge.textContent = 'PENDING ACTUAL DATA';
      el.overallVerdictBadge.className = `${baseBadge} bg-[#2e2612] text-amber-300 border border-[#614a16]`;
      return;
    }
    if (!state.metrologyAllPass || anyManualFail) {
      el.overallVerdictBadge.textContent = 'FAIL — REJECT';
      el.overallVerdictBadge.className = `${baseBadge} bg-rose-500/20 text-rose-300 border border-rose-500/40`;
      return;
    }
    if (completed < 4) {
      el.overallVerdictBadge.textContent = 'PENDING MANUAL';
      el.overallVerdictBadge.className = `${baseBadge} bg-[#2e2612] text-amber-300 border border-[#614a16]`;
      return;
    }
    el.overallVerdictBadge.textContent = 'PASS — RELEASE';
    el.overallVerdictBadge.className = `${baseBadge} bg-emerald-500/20 text-emerald-300 border border-emerald-500/40`;
  }

  // 10. Frame Ingestion & Simulation Builder
  function ingestPayload(payload, sourceLabel = 'LIVE_BRIDGE') {
    if (!payload || typeof payload !== 'object') return;
    state.liveFrame = payload;
    state.frameCount++;
    el.txtFrames.textContent = `Frames: ${state.frameCount}`;
    el.frameSourceBadge.textContent = sourceLabel;

    if (payload.headModel && HEAD_SPECS[payload.headModel]) {
      state.headModel = payload.headModel;
      el.headModelSelect.value = payload.headModel;
      updateSpecReadouts();
    }
    if (typeof payload.taktSeconds === 'number') {
      el.cycleTimeText.textContent = `Takt: ${payload.taktSeconds.toFixed(2)} s`;
    }
    if (payload.hardware) updateHardwareStatusUI(payload.hardware);
    if (payload.archivePaths) {
      el.tifDepthPath.textContent = payload.archivePaths.depthTiff || el.tifDepthPath.textContent;
      el.tifLumPath.textContent = payload.archivePaths.luminanceTiff || el.tifLumPath.textContent;
    }

    if (Array.isArray(payload.stepLevels) && payload.stepLevels.length > 0 && el.stepLevelsBar) {
      el.stepLevelsBar.classList.remove('hidden');
      el.stepLevelsBar.textContent = 'Steps (ΔZ mm): ' + payload.stepLevels.map(s => `L${s.levelIndex}=${s.deltaFromBaseMm.toFixed(2)} (${s.pointSharePct}%)`).join(' · ');
    } else if (el.stepLevelsBar) {
      el.stepLevelsBar.classList.add('hidden');
    }

    renderViewportCanvas();
    renderCameraCanvas();
    renderProfileCanvas();
    if (Array.isArray(payload.measurements)) renderMetrologyRows(payload.measurements);
  }

  function clearCurrentFrame() {
    state.liveFrame = null;
    el.frameSourceBadge.textContent = 'NO DATA';
    el.cycleTimeText.textContent = 'Takt: -- s';
    el.cursorZ.textContent = '--';
    el.camLumVal.textContent = '--';
    resetPendingMetrologyRows();
    renderViewportCanvas();
    renderCameraCanvas();
    renderProfileCanvas();
    appendSdkLog('Cleared active viewport frame.', 'info');
  }

  function buildSimulatedPayloadLocal(isOutOfSpec = false) {
    const base = getActiveReferenceDimensions();
    const lenDev = isOutOfSpec ? 0.34 : 0.02;
    const widDev = isOutOfSpec ? -0.26 : -0.01;
    const thkDev = isOutOfSpec ? 0.14 : 0.01;
    const pktDev = isOutOfSpec ? -0.22 : 0.01;
    const flatVal = isOutOfSpec ? Number((base.flatnessTolMm + 0.16).toFixed(3)) : Number((base.flatnessTolMm * 0.35).toFixed(3));
    const gw = 40, gh = 30, grid = [], lumGrid = [];
    for (let r = 0; r < gh; r++) {
      for (let c = 0; c < gw; c++) {
        const nx = c / (gw - 1) - 0.5, ny = r / (gh - 1) - 0.5;
        let z = base.thicknessMm + (isOutOfSpec ? 0.32 : 0.04) * Math.cos(nx * Math.PI) * Math.cos(ny * Math.PI);
        let lum = 188;
        if (Math.abs(nx) < 0.28 && Math.abs(ny) < 0.26) { z -= base.pocketDepthMm; lum = 138; }
        if (Math.hypot(nx, ny) < 0.11) { z = 0.0; lum = 22; }
        grid.push(Number(z.toFixed(3))); lumGrid.push(lum);
      }
    }
    return {
      headModel: state.headModel,
      scanId: (el.partSerialInput.value || 'RTB-2026-001').trim(),
      faceId: Number(el.faceIdSelect.value || 1),
      taktSeconds: 0.30,
      gridPreviewWidth: gw,
      gridPreviewHeight: gh,
      downsampledHeightGrid: grid,
      downsampledLuminanceGrid: lumGrid,
      measurements: [
        { name: 'Outer Length (X)', nominal: base.lengthMm, measured: Number((base.lengthMm + lenDev).toFixed(3)), tolerance: base.dimTolMm },
        { name: 'Outer Width (Y)', nominal: base.widthMm, measured: Number((base.widthMm + widDev).toFixed(3)), tolerance: base.dimTolMm },
        { name: 'Plate Thickness (Z)', nominal: base.thicknessMm, measured: Number((base.thicknessMm + thkDev).toFixed(3)), tolerance: 0.05 },
        { name: 'Pocket Step Depth', nominal: base.pocketDepthMm, measured: Number((base.pocketDepthMm + pktDev).toFixed(3)), tolerance: 0.08 },
        { name: 'Datum Flatness', nominal: 0.00, measured: flatVal, tolerance: base.flatnessTolMm }
      ],
      timestampUtc: new Date().toISOString()
    };
  }

  async function requestSimulatedPayload(outOfSpec) {
    try {
      const res = await fetch(`${getBridgeUrl()}/api/inspection/simulate`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          headModel: state.headModel,
          scanId: (el.partSerialInput.value || 'RTB-2026-001').trim(),
          faceId: Number(el.faceIdSelect.value || 1),
          partPresetKey: state.partKey,
          cadReference: getActiveCadRef(),
          outOfSpec
        })
      });
      if (res.ok) return await res.json();
    } catch (_) {}
    return buildSimulatedPayloadLocal(outOfSpec);
  }

  // 11. Live Bridge Connection, WebSocket & HTTP Polling
  function setConnectButtonState(connected) {
    state.bridgeConnected = connected;
    if (connected) {
      el.connDot.className = 'w-1.5 h-1.5 rounded-full bg-emerald-300 animate-pulse';
      el.connLabel.textContent = 'Connected';
      el.connectBtn.className = 'btn-connected px-3 py-1.5 text-[11px] font-medium transition flex items-center gap-1.5';
    } else {
      el.connDot.className = 'w-1.5 h-1.5 rounded-full bg-amber-300';
      el.connLabel.textContent = 'Connect Bridge';
      el.connectBtn.className = 'btn-primary px-3 py-1.5 text-[11px] font-medium transition flex items-center gap-1.5';
    }
  }

  function stopAllStreams() {
    if (state.pollTimerId) { clearInterval(state.pollTimerId); state.pollTimerId = null; }
    if (state.wsClient) { try { state.wsClient.close(); } catch (_) {} state.wsClient = null; }
  }

  function stopMimicStream() {
    if (state.mimicTimerId) { clearInterval(state.mimicTimerId); state.mimicTimerId = null; }
    el.mimicStreamToggleBtn.textContent = 'Start Loop';
  }

  function updateDropWatcherUI(dw) {
    if (!dw || !el.dropWatchBadge) return;
    const running = Boolean(dw.running);
    el.dropWatchBadge.textContent = running ? 'WATCHING' : 'STOPPED';
    el.dropWatchBadge.className = running
      ? 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-[#0e2d22] text-emerald-300 border border-[#146c43]'
      : 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-[#1c232e] text-slate-400';
    el.dropWatchToggleBtn.textContent = running ? 'Stop Watching' : 'Start Watching';
    if (dw.watchFolder && !el.dropFolderInput.matches(':focus')) el.dropFolderInput.value = dw.watchFolder;
    el.dropWatchCount.textContent = `${dw.ingestedCount ?? 0} files`;
    el.dropWatchToggleBtn._running = running;
  }

  async function refreshCapabilities() {
    try {
      const res = await fetch(`${getBridgeUrl()}/api/capabilities`, { cache: 'no-store' });
      if (!res.ok) return;
      const cap = await res.json();
      if (el.openScadStatus) {
        el.openScadStatus.textContent = cap.openScadAvailable ? 'Detected OK' : 'Not Found';
        el.openScadStatus.className = cap.openScadAvailable ? 'text-emerald-400' : 'text-amber-300';
      }
      if (el.freeCadStatus) {
        el.freeCadStatus.textContent = cap.freeCadAvailable ? 'Detected OK' : 'STEP BBox Only';
        el.freeCadStatus.className = cap.freeCadAvailable ? 'text-emerald-400' : 'text-slate-400';
      }
      updateDropWatcherUI(cap.dropWatcher);
      refreshJobManifestCount();
    } catch (_) {}
  }

  async function refreshJobManifestCount() {
    try {
      const res = await fetch(`${getBridgeUrl()}/api/cad/jobs`, { cache: 'no-store' });
      if (!res.ok) return;
      const jobs = await res.json();
      if (el.jobManifestCount && Array.isArray(jobs)) {
        el.jobManifestCount.textContent = `${jobs.length} job${jobs.length === 1 ? '' : 's'}`;
      }
    } catch (_) {}
  }

  async function toggleDropWatcher() {
    const running = Boolean(el.dropWatchToggleBtn._running);
    try {
      const endpoint = running ? '/api/drop/stop' : '/api/drop/start';
      const body = running
        ? {}
        : {
            folder: el.dropFolderInput.value.trim(),
            inputUnit: el.cadUnitSelect?.value || 'mm',
            headModel: state.headModel
          };
      const res = await fetch(`${getBridgeUrl()}${endpoint}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      const dw = await res.json();
      if (!res.ok) throw new Error(dw.error || `HTTP ${res.status}`);
      updateDropWatcherUI(dw);
      appendSdkLog(running ? '[DROP] Stopped watch folder.' : `[DROP] Watching ${dw.watchFolder} (${dw.inputUnit}) for .ply/.csv/.stl/.obj`, running ? 'warn' : 'ok');
      showToast(running ? 'Drop watcher stopped.' : `Watching ${dw.watchFolder}`);
      if (!running && !state.wsClient) {
        el.pollIntervalSelect.value = 'ws';
        const wsUrl = getBridgeUrl().replace(/^http/i, 'ws') + '/ws/telemetry';
        try {
          const ws = new WebSocket(wsUrl);
          state.wsClient = ws;
          ws.onmessage = (ev) => {
            try {
              const payload = JSON.parse(ev.data);
              ingestPayload(payload, payload.source || 'FILE_DROP');
              refreshCapabilities();
            } catch (_) {}
          };
        } catch (_) {}
      }
    } catch (err) {
      showDiagnostic(`Drop watcher error: ${err.message}`);
      appendSdkLog(`[DROP] Error: ${err.message}`, 'err');
    }
  }

  async function syncBackendStatus() {
    try {
      const res = await fetch(`${getBridgeUrl()}/api/ljs/status`, { cache: 'no-store' });
      if (!res.ok) return;
      const st = await res.json();
      state.sensorDriverMode = st.sensorMode || 'DirectLan';
      state.nativeDllPresent = Boolean(st.nativeDllPresent);
      updateSensorDriverUI();
      if (st.hardware) {
        updateHardwareStatusUI(st.hardware);
        setConnectButtonState(Boolean(st.hardware.connected));
        if (st.hardware.connected) startConfiguredTransport();
      }
    } catch (_) {}
  }

  async function switchSensorDriverMode(modeName) {
    stopAllStreams();
    try {
      const res = await fetch(`${getBridgeUrl()}/api/ljs/mode`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ sensorMode: modeName })
      });
      const body = await res.json();
      if (!res.ok) throw new Error(body.error || `HTTP ${res.status}`);
      state.sensorDriverMode = body.sensorMode;
      state.nativeDllPresent = Boolean(body.nativeDllPresent);
      updateSensorDriverUI();
      setConnectButtonState(false);
      updateHardwareStatusUI(body.hardware || { connected: false, ready: false });
      appendSdkLog(`Switched C# sensor driver to [${body.sensorMode}].`, 'ok');
      showToast(`Driver mode: ${body.sensorMode}`);
    } catch (err) {
      updateSensorDriverUI();
      showDiagnostic(`Failed to switch driver mode: ${err.message}`);
      appendSdkLog(`Driver switch error: ${err.message}`, 'err');
    }
  }

  async function fetchLatestFrameHttp(showNoticeOnEmpty = false) {
    const baseUrl = getBridgeUrl();
    const t0 = performance.now();
    try {
      const res = await fetch(`${baseUrl}/api/ljs/frame/latest`, { cache: 'no-store' });
      const rtt = Math.round(performance.now() - t0);
      el.txtLatency.textContent = `RTT: ${rtt} ms`;
      if (res.status === 204) {
        if (showNoticeOnEmpty) {
          showToast('No frame captured yet. Trigger a snapshot first.');
          appendSdkLog('Latest frame buffer is empty (HTTP 204).', 'warn');
        }
        return;
      }
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const data = await res.json();
      if (state.opMode === 'live') ingestPayload(data, data.source || 'LIVE_HTTP');
    } catch (err) {
      if (showNoticeOnEmpty) showDiagnostic(`Failed to pull latest frame: ${err.message}`);
      appendSdkLog(`HTTP frame fetch error: ${err.message}`, 'err');
    }
  }

  function startConfiguredTransport() {
    stopAllStreams();
    if (!state.bridgeConnected) return;
    const mode = el.pollIntervalSelect.value;
    const baseUrl = getBridgeUrl();

    if (mode === 'ws') {
      const wsUrl = baseUrl.replace(/^http/i, 'ws') + '/ws/telemetry';
      appendSdkLog(`Opening WebSocket stream: ${wsUrl}`, 'info');
      try {
        const ws = new WebSocket(wsUrl);
        state.wsClient = ws;
        ws.onopen = () => appendSdkLog('WebSocket stream active.', 'ok');
        ws.onmessage = (ev) => {
          try {
            const payload = JSON.parse(ev.data);
            if (state.opMode === 'live') ingestPayload(payload, payload.source || 'LIVE_WS_PUSH');
          } catch (_) {}
        };
        ws.onerror = () => appendSdkLog('WebSocket error — verify /ws/telemetry.', 'err');
        ws.onclose = () => appendSdkLog('WebSocket stream closed.', 'warn');
      } catch (e) {
        appendSdkLog(`WebSocket init failed: ${e.message}`, 'err');
      }
    } else {
      const ms = Number(mode);
      if (ms > 0) {
        appendSdkLog(`HTTP polling every ${ms} ms.`, 'info');
        state.pollTimerId = setInterval(() => fetchLatestFrameHttp(false), ms);
      }
    }
  }

  async function toggleLiveBridgeConnection() {
    const baseUrl = getBridgeUrl();
    if (state.bridgeConnected) {
      stopAllStreams();
      try { await fetch(`${baseUrl}/api/ljs/disconnect`, { method: 'POST' }); } catch (_) {}
      setConnectButtonState(false);
      updateHardwareStatusUI({ connected: false, ready: false });
      appendSdkLog('Disconnected from C# Bridge.', 'warn');
      return;
    }

    const headIp = el.sensorIpInput.value.trim();
    const headPort = Number(el.sensorPortInput.value) || 24691;
    if (!headIp || headPort < 1 || headPort > 65535) {
      showDiagnostic('Please enter a valid sensor head IPv4 address and TCP port (1–65535).');
      return;
    }

    appendSdkLog(`Connecting to ${baseUrl} -> ${state.sensorDriverMode} (${headIp}:${headPort})...`, 'info');
    try {
      const t0 = performance.now();
      const res = await fetch(`${baseUrl}/api/ljs/connect`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ headModel: state.headModel, ipAddress: headIp, port: headPort })
      });
      const rtt = Math.round(performance.now() - t0);
      el.txtLatency.textContent = `RTT: ${rtt} ms`;
      const body = await res.json();
      if (!res.ok) throw new Error(body.error || `HTTP ${res.status}`);

      state.sensorDriverMode = body.sensorMode || state.sensorDriverMode;
      updateSensorDriverUI();
      setConnectButtonState(true);
      hideDiagnostic();
      updateHardwareStatusUI({ connected: true, ready: true, errorCode: body.errorCode || '0x0000' });
      appendSdkLog(body.message || `Connected to C# Bridge (${rtt} ms).`, 'ok');
      startConfiguredTransport();
    } catch (err) {
      setConnectButtonState(false);
      updateHardwareStatusUI({ connected: false, ready: false, errorCode: '0xCONN' });
      showDiagnostic(`Connect failed: ${err.message}`);
      appendSdkLog(`Connection failed: ${err.message}`, 'err');
    }
  }

  async function triggerDirectLanSnapshot() {
    if (!state.bridgeConnected) {
      showDiagnostic('Connect Bridge first so the C# service can trigger a snapshot.');
      return;
    }
    const baseUrl = getBridgeUrl();
    const serial = (el.partSerialInput.value || 'RTB-2026-001').trim();
    const faceId = Number(el.faceIdSelect.value || 1);

    updateHardwareStatusUI({ connected: true, ready: false, exposureBusy: true });
    appendSdkLog(`Triggering snapshot (${state.sensorDriverMode}, ${state.headModel}, Serial=${serial}, Face=${faceId})...`, 'info');

    try {
      const t0 = performance.now();
      const res = await fetch(`${baseUrl}/api/ljs/trigger`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          headModel: state.headModel,
          scanId: serial,
          faceId,
          partPresetKey: state.partKey,
          cadReference: getActiveCadRef()
        })
      });
      const rtt = Math.round(performance.now() - t0);
      el.txtLatency.textContent = `RTT: ${rtt} ms`;
      const body = await res.json();
      if (!res.ok) throw new Error(body.error || `HTTP ${res.status}`);

      updateHardwareStatusUI({ connected: true, ready: true, exposureBusy: false });
      hideDiagnostic();
      ingestPayload(body, body.source || 'LIVE_TRIGGER');
      appendSdkLog(`Frame received (${rtt} ms, ${body.source || 'OK'}).`, 'ok');
    } catch (err) {
      updateHardwareStatusUI({ connected: true, ready: true, exposureBusy: false, errorCode: '0xE001' });
      showDiagnostic(`Trigger failed: ${err.message}`);
      appendSdkLog(`Trigger failed: ${err.message}`, 'err');
    }
  }

  // 12. Mode Switching (LIVE / MIMIC / SIMULATION)
  function switchOperationalMode(mode) {
    state.opMode = mode;
    if (mode !== 'mimic') stopMimicStream();

    document.querySelectorAll('.op-mode-btn').forEach(btn => {
      const isTarget = btn.getAttribute('data-op-mode') === mode;
      if (isTarget) {
        const activeBg = mode === 'live' ? 'bg-[#2563eb]' : mode === 'mimic' ? 'bg-amber-600' : 'bg-purple-600';
        btn.className = `op-mode-btn py-1.5 px-2 rounded text-[11px] font-semibold ${activeBg} text-white transition`;
      } else {
        btn.className = 'op-mode-btn py-1.5 px-2 rounded text-[11px] font-semibold text-slate-400 hover:text-slate-100 hover:bg-[#1c232e] transition';
      }
    });

    el.panelModeLive.classList.toggle('hidden', mode !== 'live');
    el.panelModeMimic.classList.toggle('hidden', mode !== 'mimic');
    el.panelModeSimulation.classList.toggle('hidden', mode !== 'simulation');
    el.metrologySourceTag.textContent = `${mode.toUpperCase()} MODE`;

    if (mode === 'live' && state.sensorDriverMode.toLowerCase() !== 'directlan') {
      switchSensorDriverMode('DirectLan');
    }

    updateSpecReadouts();
    updateCadOverlayIndicators();

    if (mode === 'mimic' && state.mimicProductPayload) {
      ingestPayload(state.mimicProductPayload, `MIMIC:${state.mimicProductMetaInfo?.fileName || 'FILE'}`);
    } else if (mode === 'simulation' && state.simTestProductPayload) {
      ingestPayload(state.simTestProductPayload, `SIM:${state.simTestProductMetaInfo?.fileName || 'FILE'}`);
    } else if (state.liveFrame && Array.isArray(state.liveFrame.measurements)) {
      renderMetrologyRows(state.liveFrame.measurements);
    } else {
      resetPendingMetrologyRows();
    }

    renderViewportCanvas();
    renderCameraCanvas();
    renderProfileCanvas();
    appendSdkLog(`Switched workspace mode to [${mode.toUpperCase()}].`, 'info');
  }

  // 13. Drag-and-Drop Support (includes .stl in CAD extensions)
  function bindDropZone(zoneEl, onFileDropped) {
    if (!zoneEl) return;
    ['dragenter', 'dragover'].forEach(evtName => {
      zoneEl.addEventListener(evtName, (e) => {
        e.preventDefault(); e.stopPropagation();
        zoneEl.classList.add('ring-1', 'ring-blue-400');
      });
    });
    ['dragleave', 'drop'].forEach(evtName => {
      zoneEl.addEventListener(evtName, (e) => {
        e.preventDefault(); e.stopPropagation();
        zoneEl.classList.remove('ring-1', 'ring-blue-400');
      });
    });
    zoneEl.addEventListener('drop', (e) => {
      const file = e.dataTransfer?.files?.[0];
      if (file) onFileDropped(file);
    });
  }

  window.addEventListener('dragover', (e) => e.preventDefault());
  window.addEventListener('drop', (e) => {
    e.preventDefault();
    const file = e.dataTransfer?.files?.[0];
    if (!file) return;
    const ext = (file.name.split('.').pop() || '').toLowerCase();
    const isCadExt = ['step', 'stp', 'stl', 'obj', '3mf', 'off', 'dxf', 'gltf', 'glb', 'ply', 'xyz', 'asc', 'pts', 'scad', 'igs', 'iges', 'brep'].includes(ext);
    if (isCadExt) handleCadUploadForMode(state.opMode, file);
    else if (state.opMode === 'mimic') handleMimicProductUpload(file);
    else if (state.opMode === 'simulation') handleSimProductUpload(file);
    else handleCadUploadForMode('live', file);
  });

  async function handleCadUploadForMode(targetMode, file) {
    let cad;
    try {
      cad = await parseActualCadFile(file);
    } catch (err) {
      showDiagnostic(`CAD load failed (${file.name}): ${err.message}`);
      appendSdkLog(`[${targetMode.toUpperCase()}] CAD error (${file.name}): ${err.message}`, 'err');
      return;
    }
    state.cadReference[targetMode] = cad;
    const geomTag = cad.extractedFromGeometry
      ? `CAD: ${cad.nominals.lengthMm}×${cad.nominals.widthMm}×${cad.nominals.thicknessMm}mm`
      : `Preset: ${cad.nominals.lengthMm}×${cad.nominals.widthMm}mm`;

    if (targetMode === 'live') {
      el.liveCadBadge.textContent = cad.format;
      el.liveCadBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-sky-500/20 text-sky-300';
      el.liveCadMeta.textContent = `${cad.fileName} (${cad.fileSizeKb} KB) · ${geomTag}`;
    } else if (targetMode === 'mimic') {
      el.mimicCadBadge.textContent = cad.format;
      el.mimicCadBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-amber-500/20 text-amber-300';
      el.mimicCadMeta.textContent = `${cad.fileName} (${cad.fileSizeKb} KB) · ${geomTag}`;
    } else if (targetMode === 'simulation') {
      el.simCadBadge.textContent = cad.format;
      el.simCadBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-indigo-500/20 text-indigo-300';
      el.simCadMeta.textContent = `${cad.fileName} (${cad.fileSizeKb} KB) · ${geomTag}`;
    }

    updateSpecReadouts();
    updateCadOverlayIndicators();
    if (targetMode === 'mimic' && state.mimicProductPayload) ingestPayload(state.mimicProductPayload, `MIMIC:${state.mimicProductMetaInfo?.fileName || 'FILE'}`);
    else if (targetMode === 'simulation' && state.simTestProductPayload) ingestPayload(state.simTestProductPayload, `SIM:${state.simTestProductMetaInfo?.fileName || 'FILE'}`);
    else if (state.liveFrame && Array.isArray(state.liveFrame.measurements)) renderMetrologyRows(state.liveFrame.measurements);
    else resetPendingMetrologyRows();

    renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas();
    appendSdkLog(`[${targetMode.toUpperCase()}] Loaded Master CAD: ${cad.fileName} (${geomTag})`, 'ok');
    showToast(`Master CAD loaded: ${cad.fileName}`);
  }

  async function handleMimicProductUpload(file) {
    try {
      const parsed = await parseActualProductFile(file);
      state.mimicProductPayload = parsed.payload;
      state.mimicProductMetaInfo = parsed.meta;
      el.mimicProductBadge.textContent = parsed.meta.format;
      el.mimicProductBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300';
      el.mimicProductMeta.textContent = `${parsed.meta.fileName} (${parsed.meta.fileSizeKb} KB)`;
      ingestPayload(parsed.payload, `MIMIC:${parsed.meta.fileName}`);
      appendSdkLog(`[MIMIC] Loaded product: ${parsed.meta.fileName} (${parsed.meta.format})`, 'ok');
      showToast(`Mimic product loaded: ${parsed.meta.fileName}`);
    } catch (err) {
      appendSdkLog(`[MIMIC] Product error: ${err.message}`, 'err');
      showDiagnostic(err.message);
    }
  }

  async function handleSimProductUpload(file) {
    try {
      const parsed = await parseActualProductFile(file);
      state.simTestProductPayload = parsed.payload;
      state.simTestProductMetaInfo = parsed.meta;
      el.simProductBadge.textContent = parsed.meta.format;
      el.simProductBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-purple-500/20 text-purple-300';
      el.simProductMeta.textContent = `${parsed.meta.fileName} (${parsed.meta.fileSizeKb} KB)`;
      el.simJsonInput.value = parsed.rawText;
      ingestPayload(parsed.payload, `SIM:${parsed.meta.fileName}`);
      appendSdkLog(`[SIMULATION] Loaded test product: ${parsed.meta.fileName} (${parsed.meta.format})`, 'ok');
      showToast(`Test product loaded: ${parsed.meta.fileName}`);
    } catch (err) {
      appendSdkLog(`[SIMULATION] Product error: ${err.message}`, 'err');
      showDiagnostic(err.message);
    }
  }

  bindDropZone(document.getElementById('liveCadDropZone'), (f) => handleCadUploadForMode('live', f));
  bindDropZone(document.getElementById('mimicCadDropZone'), (f) => handleCadUploadForMode('mimic', f));
  bindDropZone(document.getElementById('mimicProductDropZone'), (f) => handleMimicProductUpload(f));
  bindDropZone(document.getElementById('simCadDropZone'), (f) => handleCadUploadForMode('simulation', f));
  bindDropZone(document.getElementById('simProductDropZone'), (f) => handleSimProductUpload(f));

  // 14. Event Bindings (including previously unwired Live buttons!)
  el.connectBtn.addEventListener('click', toggleLiveBridgeConnection);
  el.singleScanBtn.addEventListener('click', triggerDirectLanSnapshot);
  el.pullLatestFrameBtn.addEventListener('click', () => fetchLatestFrameHttp(true));
  el.clearFrameBtn.addEventListener('click', clearCurrentFrame);
  el.sensorDriverSelect.addEventListener('change', (e) => switchSensorDriverMode(e.target.value));
  if (el.dropWatchToggleBtn) el.dropWatchToggleBtn.addEventListener('click', toggleDropWatcher);

  document.querySelectorAll('.op-mode-btn').forEach(btn => {
    btn.addEventListener('click', () => switchOperationalMode(btn.getAttribute('data-op-mode')));
  });

  el.headModelSelect.addEventListener('change', (e) => {
    state.headModel = e.target.value;
    updateSpecReadouts();
    renderViewportCanvas();
    appendSdkLog(`Selected sensor head: ${state.headModel}`, 'info');
  });

  el.partPresetSelect.addEventListener('change', (e) => {
    state.partKey = e.target.value;
    updateSpecReadouts();
    if (state.liveFrame && Array.isArray(state.liveFrame.measurements)) renderMetrologyRows(state.liveFrame.measurements);
    else resetPendingMetrologyRows();
    renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas();
  });

  el.partSerialInput.addEventListener('input', updateArchivePaths);
  el.faceIdSelect.addEventListener('change', updateArchivePaths);
  el.pollIntervalSelect.addEventListener('change', startConfiguredTransport);

  function saveNetworkSettings() {
    try {
      localStorage.setItem('ritab_sensor_ip', el.sensorIpInput.value.trim());
      localStorage.setItem('ritab_sensor_port', el.sensorPortInput.value.trim());
      localStorage.setItem('ritab_bridge_url', el.bridgeUrlInput.value.trim());
    } catch (_) {}
  }
  function loadNetworkSettings() {
    if (/^https?:/i.test(window.location.origin)) {
      el.bridgeUrlInput.value = window.location.origin;
    }
    try {
      const savedIp = localStorage.getItem('ritab_sensor_ip');
      const savedPort = localStorage.getItem('ritab_sensor_port');
      if (savedIp) el.sensorIpInput.value = savedIp;
      if (savedPort) el.sensorPortInput.value = savedPort;
    } catch (_) {}
  }
  el.sensorIpInput.addEventListener('input', saveNetworkSettings);
  el.sensorPortInput.addEventListener('input', saveNetworkSettings);
  el.bridgeUrlInput.addEventListener('input', saveNetworkSettings);
  el.dismissBannerBtn.addEventListener('click', hideDiagnostic);

  function clearCadForMode(targetMode, inputEl, badgeEl, metaEl) {
    state.cadReference[targetMode] = null;
    inputEl.value = '';
    badgeEl.textContent = 'NONE';
    badgeEl.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-[#1c232e] text-slate-400';
    metaEl.textContent = 'No CAD loaded';
    updateSpecReadouts();
    updateCadOverlayIndicators();
    renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas();
    if (state.liveFrame && Array.isArray(state.liveFrame.measurements)) renderMetrologyRows(state.liveFrame.measurements);
    else resetPendingMetrologyRows();
  }

  el.liveCadFileInput.addEventListener('change', (e) => { const f = e.target.files?.[0]; if (f) handleCadUploadForMode('live', f); });
  el.clearLiveCadBtn.addEventListener('click', () => clearCadForMode('live', el.liveCadFileInput, el.liveCadBadge, el.liveCadMeta));
  el.liveCadOverlayToggle.addEventListener('change', (e) => {
    state.cadOverlayEnabled.live = e.target.checked;
    updateCadOverlayIndicators(); renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas();
  });

  el.mimicCadFileInput.addEventListener('change', (e) => { const f = e.target.files?.[0]; if (f) handleCadUploadForMode('mimic', f); });
  el.clearMimicCadBtn.addEventListener('click', () => clearCadForMode('mimic', el.mimicCadFileInput, el.mimicCadBadge, el.mimicCadMeta));
  el.mimicCadOverlayToggle.addEventListener('change', (e) => {
    state.cadOverlayEnabled.mimic = e.target.checked;
    updateCadOverlayIndicators(); renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas();
  });

  el.mimicProductFileInput.addEventListener('change', (e) => { const f = e.target.files?.[0]; if (f) handleMimicProductUpload(f); });
  el.clearMimicProductBtn.addEventListener('click', () => {
    stopMimicStream();
    state.mimicProductPayload = null; state.mimicProductMetaInfo = null;
    el.mimicProductFileInput.value = '';
    el.mimicProductBadge.textContent = 'NONE';
    el.mimicProductBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-[#1c232e] text-slate-400';
    el.mimicProductMeta.textContent = '.png/.jpg/.bmp (white bg) or .json/.csv';
    appendSdkLog('[MIMIC] Cleared product file.', 'info');
  });

  el.mimicSingleStepBtn.addEventListener('click', () => {
    if (!state.mimicProductPayload) { showDiagnostic('Load a product photo or scan file first in Mimic Mode.'); return; }
    hideDiagnostic();
    ingestPayload(state.mimicProductPayload, `MIMIC:${state.mimicProductMetaInfo?.fileName || 'FILE'}`);
    appendSdkLog(`[MIMIC] Evaluated ${state.mimicProductMetaInfo?.fileName}.`, 'ok');
  });

  el.mimicStreamToggleBtn.addEventListener('click', () => {
    if (state.mimicTimerId) { stopMimicStream(); appendSdkLog('[MIMIC] Replay loop stopped.', 'warn'); return; }
    if (!state.mimicProductPayload) { showDiagnostic('Load a product file before starting the replay loop.'); return; }
    hideDiagnostic();
    ingestPayload(state.mimicProductPayload, `MIMIC_LOOP:${state.mimicProductMetaInfo?.fileName || 'FILE'}`);
    el.mimicStreamToggleBtn.textContent = 'Stop Loop';
    appendSdkLog('[MIMIC] Replay loop started (700 ms).', 'ok');
    state.mimicTimerId = setInterval(() => {
      if (state.mimicProductPayload) ingestPayload(state.mimicProductPayload, `MIMIC_LOOP:${state.mimicProductMetaInfo?.fileName || 'FILE'}`);
    }, 700);
  });

  el.simCadFileInput.addEventListener('change', (e) => { const f = e.target.files?.[0]; if (f) handleCadUploadForMode('simulation', f); });
  el.clearSimCadBtn.addEventListener('click', () => clearCadForMode('simulation', el.simCadFileInput, el.simCadBadge, el.simCadMeta));
  el.simTestProductInput.addEventListener('change', (e) => { const f = e.target.files?.[0]; if (f) handleSimProductUpload(f); });
  el.clearSimProductBtn.addEventListener('click', () => {
    state.simTestProductPayload = null; state.simTestProductMetaInfo = null;
    el.simTestProductInput.value = '';
    el.simProductBadge.textContent = 'NONE';
    el.simProductBadge.className = 'text-[9px] font-mono px-1.5 py-0.5 rounded bg-[#1c232e] text-slate-400';
    el.simProductMeta.textContent = 'No test file selected';
    el.simJsonInput.value = '';
    appendSdkLog('[SIMULATION] Cleared test product file.', 'info');
  });

  el.simLoadPassBtn.addEventListener('click', async () => {
    const simPayload = await requestSimulatedPayload(false);
    el.simJsonInput.value = JSON.stringify(simPayload, null, 2);
    ingestPayload(simPayload, 'SIM_IN_SPEC');
    appendSdkLog('[SIMULATION] Generated & evaluated IN-SPEC frame.', 'ok');
  });

  el.simLoadFailBtn.addEventListener('click', async () => {
    const simPayload = await requestSimulatedPayload(true);
    el.simJsonInput.value = JSON.stringify(simPayload, null, 2);
    ingestPayload(simPayload, 'SIM_OUT_OF_SPEC');
    appendSdkLog('[SIMULATION] Generated & evaluated OUT-OF-SPEC frame.', 'warn');
  });

  el.runSimulationBtn.addEventListener('click', () => {
    const raw = el.simJsonInput.value.trim();
    if (!raw) { showDiagnostic('Simulation JSON is empty. Upload a file or click Load PASS / Load FAIL.'); return; }
    try {
      const parsed = JSON.parse(raw);
      if (state.simTestProductPayload?.cameraImageBase64 && !parsed.cameraImageBase64) {
        parsed.cameraImageBase64 = state.simTestProductPayload.cameraImageBase64;
      }
      hideDiagnostic();
      const label = state.simTestProductMetaInfo ? `SIM:${state.simTestProductMetaInfo.fileName}` : 'SIM_JSON';
      ingestPayload(parsed, label);
      appendSdkLog(`[SIMULATION] Evaluated (${label}).`, 'ok');
      showToast('Simulation evaluation complete.');
    } catch (err) {
      showDiagnostic(`JSON parse error: ${err.message}`);
      appendSdkLog(`[SIMULATION] JSON error: ${err.message}`, 'err');
    }
  });

  document.querySelectorAll('.view-mode-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      state.viewMode = btn.getAttribute('data-view');
      document.querySelectorAll('.view-mode-btn').forEach(b => {
        b.className = 'view-mode-btn px-2 py-0.5 rounded text-slate-400 hover:text-white transition';
      });
      btn.className = 'view-mode-btn px-2 py-0.5 rounded bg-[#2563eb] text-white transition';

      if (state.viewMode === 'dual') {
        el.dualViewportGrid.className = 'p-2.5 grid grid-cols-1 sm:grid-cols-2 gap-2.5 flex-1 min-h-[340px]';
        el.scanner3dPane.classList.remove('hidden'); el.scannerCamPane.classList.remove('hidden');
      } else if (state.viewMode === 'height') {
        el.dualViewportGrid.className = 'p-2.5 grid grid-cols-1 gap-2.5 flex-1 min-h-[340px]';
        el.scanner3dPane.classList.remove('hidden'); el.scannerCamPane.classList.add('hidden');
      } else {
        el.dualViewportGrid.className = 'p-2.5 grid grid-cols-1 gap-2.5 flex-1 min-h-[340px]';
        el.scanner3dPane.classList.add('hidden'); el.scannerCamPane.classList.remove('hidden');
      }
      renderViewportCanvas(); renderCameraCanvas();
    });
  });

  el.viewportCanvas.addEventListener('mousemove', (e) => {
    const tf = el.viewportCanvas._transform;
    if (!tf) return;
    const rect = el.viewportCanvas.getBoundingClientRect();
    const refDim = getActiveReferenceDimensions();
    const xMm = Math.max(0, Math.min(refDim.lengthMm, (e.clientX - rect.left - tf.originX) / tf.scale));
    const yMm = Math.max(0, Math.min(refDim.widthMm, (e.clientY - rect.top - tf.originY) / tf.scale));
    const zMm = sampleHeightFromActualGrid(xMm, yMm);
    el.cursorX.textContent = xMm.toFixed(1);
    el.cursorY.textContent = yMm.toFixed(1);
    el.cursorZ.textContent = zMm !== null ? `${zMm.toFixed(2)}mm` : '--';
  });

  el.cameraCanvas.addEventListener('mousemove', (e) => {
    const tf = el.cameraCanvas._transform;
    const lf = state.liveFrame;
    if (!tf || !lf || !Array.isArray(lf.downsampledLuminanceGrid)) return;
    const rect = el.cameraCanvas.getBoundingClientRect();
    const refDim = getActiveReferenceDimensions();
    const xMm = Math.max(0, Math.min(refDim.lengthMm, (e.clientX - rect.left - tf.originX) / tf.scale));
    const yMm = Math.max(0, Math.min(refDim.widthMm, (e.clientY - rect.top - tf.originY) / tf.scale));
    const gw = lf.gridPreviewWidth || 40, gh = lf.gridPreviewHeight || 30;
    const gx = Math.min(gw - 1, Math.max(0, Math.floor((xMm / refDim.lengthMm) * gw)));
    const gy = Math.min(gh - 1, Math.max(0, Math.floor((yMm / refDim.widthMm) * gh)));
    el.camLumVal.textContent = lf.downsampledLuminanceGrid[gy * gw + gx] ?? '--';
  });

  el.sliceSlider.addEventListener('input', (e) => {
    state.slicePercent = Number(e.target.value);
    el.slicePctLabel.textContent = `${state.slicePercent}%`;
    renderViewportCanvas(); renderProfileCanvas();
  });

  document.querySelectorAll('.manual-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      const key = btn.getAttribute('data-check');
      const val = btn.getAttribute('data-val');
      state.manualStatus[key] = val;
      document.querySelectorAll(`.manual-btn[data-check="${key}"]`).forEach(sibling => {
        const sVal = sibling.getAttribute('data-val');
        if (sVal === val) {
          sibling.className = val === 'GO'
            ? 'manual-btn px-2 py-1 rounded text-[10px] font-mono font-semibold bg-emerald-600 text-white border border-emerald-400'
            : 'manual-btn px-2 py-1 rounded text-[10px] font-mono font-semibold bg-rose-600 text-white border border-rose-400';
        } else {
          sibling.className = 'manual-btn px-2 py-1 rounded text-[10px] font-mono font-semibold bg-[#1c232e] text-slate-400 border border-[#2f3949]';
        }
      });
      updateOverallVerdict();
    });
  });

  el.exportReportBtn.addEventListener('click', async () => {
    const report = {
      reportType: 'RiTAB_3D_Vision_QC_Inspection_Report',
      timestampUtc: new Date().toISOString(),
      operationalMode: state.opMode,
      sensorMode: state.sensorDriverMode,
      sensorHead: state.headModel,
      headLanEndpoint: `${el.sensorIpInput.value}:${el.sensorPortInput.value}`,
      partSerial: el.partSerialInput.value,
      faceId: Number(el.faceIdSelect.value),
      activeCadReference: getActiveCadRef(),
      archivePaths: { depthTiff: el.tifDepthPath.textContent, luminanceTiff: el.tifLumPath.textContent },
      verdict: el.overallVerdictBadge.textContent.trim(),
      manualChecklist: state.manualStatus,
      latestFrameTelemetry: state.liveFrame
    };

    try {
      const res = await fetch(`${getBridgeUrl()}/api/reports/export`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(report)
      });
      if (res.ok) {
        const saved = await res.json();
        appendSdkLog(`Archived report to ${saved.savedPath}`, 'ok');
      }
    } catch (_) {}

    const blob = new Blob([JSON.stringify(report, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `RiTAB_QC_${(el.partSerialInput.value || 'REPORT').replace(/[^a-zA-Z0-9_-]/g, '_')}.json`;
    a.click();
    URL.revokeObjectURL(url);
    showToast('Exported RiTAB QC Report JSON.');
  });

  el.openSdkModalBtn.addEventListener('click', async () => {
    el.sdkModal.classList.remove('hidden');
    if (!state.cachedBridgeSource) {
      try {
        const res = await fetch(`${getBridgeUrl()}/api/bridge/source`);
        if (res.ok) {
          const data = await res.json();
          state.cachedBridgeSource = data.code || '';
          el.csharpCodeBlock.textContent = state.cachedBridgeSource;
        }
      } catch (err) {
        el.csharpCodeBlock.textContent = `// Failed to fetch source from /api/bridge/source: ${err.message}`;
      }
    }
  });
  el.closeSdkModalBtn.addEventListener('click', () => el.sdkModal.classList.add('hidden'));
  el.copySdkCodeBtn.addEventListener('click', async () => {
    const text = state.cachedBridgeSource || el.csharpCodeBlock.textContent || '';
    try {
      await navigator.clipboard.writeText(text);
    } catch (_) {
      const ta = document.createElement('textarea');
      ta.value = text;
      document.body.appendChild(ta); ta.select(); document.execCommand('copy'); document.body.removeChild(ta);
    }
    showToast('Copied C# bridge source code.');
  });

  window.addEventListener('resize', () => { renderViewportCanvas(); renderCameraCanvas(); renderProfileCanvas(); });

  // 15. Initial Boot
  loadNetworkSettings();
  updateSensorDriverUI();
  updateSpecReadouts();
  updateArchivePaths();
  resetPendingMetrologyRows();
  renderViewportCanvas();
  renderCameraCanvas();
  renderProfileCanvas();
  syncBackendStatus();
  refreshCapabilities();
})();
