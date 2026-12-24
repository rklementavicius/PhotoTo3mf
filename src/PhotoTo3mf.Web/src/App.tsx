import { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertCircle,
  Box,
  CheckCircle2,
  Columns2,
  Download,
  FileBox,
  Image as ImageIcon,
  Layers,
  Mountain,
  Printer,
  SquareStack,
} from 'lucide-react';
import {
  DEFAULT_SETTINGS,
  isOrnamentShape,
  type ConversionMode,
  type ConversionPreviewResult,
  type ConversionSettings,
  type FilamentCatalogItem,
  type FilamentPreset,
  type FilamentSlot,
} from './types/conversion';
import {
  analyzeImagePalette,
  downloadThreeMf,
  fetchFilamentCatalog,
  fetchFilamentPresets,
  generatePreview,
} from './services/api';
import { UploadDropzone } from './components/UploadDropzone';
import { FilamentPalettePanel } from './components/FilamentPalettePanel';
import { GeometryControls } from './components/GeometryControls';
import { Viewport3D } from './components/Viewport3D';
import { Preview2DCompare } from './components/Preview2DCompare';
import { SwapSchedulePanel } from './components/SwapSchedulePanel';
import { ThreeMfRemapperView } from './components/ThreeMfRemapperView';

const MODE_META: Record<
  ConversionMode,
  { label: string; shortDesc: string; icon: typeof Layers }
> = {
  FlatMultiColor: {
    label: 'Flat Multi-Color',
    shortDesc: 'Plokščios 1–4 spalvų dalys (padėkliukai, logotipai, paveikslai)',
    icon: SquareStack,
  },
  ReliefMultiColor: {
    label: 'Reljefinis',
    shortDesc: 'Kiekviena iš 1–4 spalvų turi savo iškilimo aukštį',
    icon: Mountain,
  },
  HueForgeLayered: {
    label: 'HueForge Sluoksniavimas',
    shortDesc: 'Z-aukščio spalvų maišymas (fotorealistiniai atspalviai iš 4 spalvų)',
    icon: Layers,
  },
};

export function App() {
  const [workspaceTab, setWorkspaceTab] = useState<'photo' | 'remap'>('photo');
  const [pendingThreeMfFile, setPendingThreeMfFile] = useState<File | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [originalUrl, setOriginalUrl] = useState<string | null>(null);
  const [settings, setSettings] = useState<ConversionSettings>(DEFAULT_SETTINGS);
  const [presets, setPresets] = useState<FilamentPreset[]>([]);
  const [catalog, setCatalog] = useState<FilamentCatalogItem[]>([]);
  const [preview, setPreview] = useState<ConversionPreviewResult | null>(null);
  const [activeView, setActiveView] = useState<'3d' | '2d'>('3d');

  const [analyzing, setAnalyzing] = useState(false);
  const [generating, setGenerating] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [windowDragOver, setWindowDragOver] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [toast, setToast] = useState<string | null>(null);

  const abortRef = useRef<AbortController | null>(null);

  // Load filament presets & PLA/PETG catalog on mount
  useEffect(() => {
    fetchFilamentPresets()
      .then(setPresets)
      .catch(() => {
        // Non-fatal if backend is still starting
      });
    fetchFilamentCatalog()
      .then(setCatalog)
      .catch(() => {
        // Non-fatal
      });

    // When launched via Windows Desktop app ("Open with" / drag file onto PhotoTo3mf.exe)
    fetch('/api/desktop/startup-file')
      .then(async (res) => {
        if (res.status !== 200) return;
        const headerName = res.headers.get('X-Startup-Filename');
        const fileName = headerName ? decodeURIComponent(headerName) : 'startup_file';
        const blob = await res.blob();
        const loadedFile = new File([blob], fileName, { type: blob.type });
        if (fileName.toLowerCase().endsWith('.3mf')) {
          setPendingThreeMfFile(loadedFile);
          setWorkspaceTab('remap');
        } else {
          setWorkspaceTab('photo');
          handleFileSelected(loadedFile);
        }
      })
      .catch(() => {
        // Not running inside Desktop host — ignore
      });
  }, []);

  // Revoke object URL on change/unmount
  useEffect(() => {
    return () => {
      if (originalUrl) URL.revokeObjectURL(originalUrl);
    };
  }, [originalUrl]);

  // Debounced live preview whenever file or settings change
  useEffect(() => {
    if (!file) return;

    const timer = window.setTimeout(() => {
      abortRef.current?.abort();
      const controller = new AbortController();
      abortRef.current = controller;

      setGenerating(true);
      setError(null);

      generatePreview(file, settings, controller.signal)
        .then((res) => {
          if (!controller.signal.aborted) {
            setPreview(res);
          }
        })
        .catch((err: unknown) => {
          if (err instanceof DOMException && err.name === 'AbortError') return;
          setError(err instanceof Error ? err.message : 'Nepavyko sugeneruoti peržiūros.');
        })
        .finally(() => {
          if (!controller.signal.aborted) {
            setGenerating(false);
          }
        });
    }, 280);

    return () => window.clearTimeout(timer);
  }, [file, settings]);

  const handleFileSelected = useCallback(
    async (selected: File) => {
      setFile(selected);
      setOriginalUrl(URL.createObjectURL(selected));
      setError(null);

      // In HueForge mode, preserve the user's chosen Grayscale / Portrait filament stack!
      // Only auto-extract K-means colors automatically when in Flat / Relief mode.
      if (settings.mode === 'HueForgeLayered') {
        return;
      }

      setAnalyzing(true);
      try {
        const activeCount = Math.max(1, settings.filaments.filter((f) => f.enabled).length);
        const analysis = await analyzeImagePalette(selected, activeCount);
        if (analysis.suggestedFilaments.length > 0) {
          setSettings((prev) => ({
            ...prev,
            maxColors: activeCount,
            filaments: mergeExtractedIntoEnabledSlots(analysis.suggestedFilaments, prev.filaments),
          }));
        }
      } catch (err) {
        setError(err instanceof Error ? err.message : 'Nepavyko išanalizuoti nuotraukos.');
      } finally {
        setAnalyzing(false);
      }
    },
    [settings.filaments, settings.mode],
  );

  const handleModeChange = (nextMode: ConversionMode) => {
    setSettings((prev) => {
      if (prev.mode === nextMode) return prev;
      if (nextMode === 'HueForgeLayered') {
        return {
          ...prev,
          mode: nextMode,
          layerHeightMm: 0.08,
          firstLayerHeightMm: 0.16,
          baseThicknessMm: 0.48,
          colorThicknessMm: 2.24,
          filaments: prev.filaments.map((f) => ({ ...f, swapHeightMm: 0 })),
        };
      }
      return {
        ...prev,
        mode: nextMode,
        layerHeightMm: 0.2,
        firstLayerHeightMm: 0.2,
        baseThicknessMm: 0.8,
        colorThicknessMm: 0.6,
      };
    });
  };

  const handleAutoExtract = async () => {
    if (!file) return;
    setAnalyzing(true);
    setError(null);
    const activeCount = Math.max(1, settings.filaments.filter((f) => f.enabled).length);
    try {
      const analysis = await analyzeImagePalette(file, activeCount);
      setSettings((prev) => ({
        ...prev,
        maxColors: activeCount,
        filaments: mergeExtractedIntoEnabledSlots(analysis.suggestedFilaments, prev.filaments),
      }));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nepavyko ištraukti spalvų.');
    } finally {
      setAnalyzing(false);
    }
  };

  const handleApplyPreset = (preset: FilamentPreset) => {
    const enabledInPreset = preset.filaments.filter((f) => f.enabled !== false).length;
    setSettings((prev) => ({
      ...prev,
      maxColors: Math.max(1, Math.min(4, enabledInPreset)),
      filaments: preset.filaments.slice(0, 4).map((f, idx) => ({
        ...f,
        slotIndex: idx + 1,
        enabled: f.enabled !== false,
      })),
    }));
  };

  const handleExport = async () => {
    if (!file) return;
    setExporting(true);
    setError(null);
    try {
      const filename = await downloadThreeMf(file, settings);
      setToast(`Eksportuota: ${filename}`);
      window.setTimeout(() => setToast(null), 4000);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nepavyko eksportuoti .3mf failo.');
    } finally {
      setExporting(false);
    }
  };

  const patchSettings = (patch: Partial<ConversionSettings>) => {
    setSettings((prev) => ({ ...prev, ...patch }));
  };

  const applyQuickPhotoStyle = (style: 'bw2' | 'bw4' | 'portrait4' | 'flatDither4') => {
    if (style === 'flatDither4') {
      setSettings((prev) => ({
        ...prev,
        mode: 'FlatMultiColor',
        maxColors: 4,
        dithering: 'FloydSteinberg',
        layerHeightMm: 0.2,
        firstLayerHeightMm: 0.2,
        baseThicknessMm: 0.8,
        colorThicknessMm: 0.6,
        sharpness: 0.55,
        localContrast: 0.3,
        filaments: prev.filaments.map((f, i) => ({ ...f, slotIndex: i + 1, enabled: true })),
      }));
      if (file) {
        analyzeImagePalette(file, 4)
          .then((res) => {
            if (res.suggestedFilaments.length > 0) {
              setSettings((prev) => ({
                ...prev,
                filaments: mergeExtractedIntoEnabledSlots(res.suggestedFilaments, prev.filaments),
              }));
            }
          })
          .catch(() => {});
      }
      return;
    }

    const presetId =
      style === 'bw2'
        ? 'hueforge-2color-bw'
        : style === 'bw4'
          ? 'hueforge-classic-bw'
          : 'hueforge-portrait-sepia';
    const found = presets.find((p) => p.id === presetId);
    const enabledCount = style === 'bw2' ? 2 : 4;

    setSettings((prev) => ({
      ...prev,
      mode: 'HueForgeLayered',
      maxColors: enabledCount,
      layerHeightMm: 0.08,
      firstLayerHeightMm: 0.16,
      baseThicknessMm: 0.48,
      colorThicknessMm: 2.24,
      sharpness: 0.5,
      localContrast: 0.3,
      heightSmoothing: 0.2,
      filaments: found
        ? found.filaments.slice(0, 4).map((f, idx) => ({
            ...f,
            slotIndex: idx + 1,
            swapHeightMm: 0,
            enabled: f.enabled !== false,
          }))
        : prev.filaments.map((f, idx) => ({
            ...f,
            slotIndex: idx + 1,
            swapHeightMm: 0,
            enabled: idx < enabledCount,
          })),
    }));
  };

  return (
    <div
      className="relative flex min-h-screen flex-col bg-[#0b0f17] text-slate-100"
      onDragOver={(e) => {
        e.preventDefault();
        if (!windowDragOver) setWindowDragOver(true);
      }}
      onDragLeave={(e) => {
        if (e.currentTarget === e.target) setWindowDragOver(false);
      }}
      onDrop={(e) => {
        e.preventDefault();
        setWindowDragOver(false);
        const dropped = e.dataTransfer.files?.[0];
        if (!dropped) return;
        if (dropped.name.toLowerCase().endsWith('.3mf')) {
          setPendingThreeMfFile(dropped);
          setWorkspaceTab('remap');
        } else {
          setWorkspaceTab('photo');
          handleFileSelected(dropped);
        }
      }}
    >
      {windowDragOver && (
        <div className="pointer-events-none fixed inset-0 z-50 flex items-center justify-center bg-slate-950/75 backdrop-blur-sm">
          <div className="rounded-2xl border-2 border-dashed border-cyan-400 bg-slate-900/95 px-10 py-8 text-center shadow-2xl">
            <div className="text-base font-bold text-cyan-200">Paleisk nuotrauką arba .3mf failą bet kur ekrane</div>
            <div className="mt-1 text-xs text-slate-400">PNG / JPG / WebP → 3MF arba esamas .3mf → Spalvų keitimas</div>
          </div>
        </div>
      )}
      {/* Top Studio Header */}
      <header className="sticky top-0 z-30 border-b border-slate-800/90 bg-[#0b0f17]/90 backdrop-blur-md">
        <div className="mx-auto flex max-w-[1680px] flex-wrap items-center justify-between gap-3 px-4 py-2.5">
          {/* Brand */}
          <div className="flex items-center gap-2.5">
            <div className="flex h-9 w-9 items-center justify-center rounded-lg bg-gradient-to-br from-cyan-400 to-blue-600 text-slate-950 shadow-lg shadow-cyan-500/20">
              <Printer className="h-5 w-5" />
            </div>
            <div>
              <div className="flex items-center gap-2">
                <h1 className="text-sm font-bold tracking-tight text-white">PhotoTo3mf Studio</h1>
                <span className="rounded bg-cyan-500/15 px-1.5 py-0.5 text-[10px] font-semibold text-cyan-300">
                  DRAFT · 4 COLORS
                </span>
              </div>
              <p className="text-[11px] text-slate-400">
                Nuotrauka → 1–4 spalvų watertight .3mf (Anycubic Slicer Next / OrcaSlicer)
              </p>
            </div>
          </div>

          {/* Workspace Switcher: Photo -> 3MF vs Existing 3MF Color Remapper */}
          <div className="flex items-center gap-1 rounded-xl border border-slate-800 bg-slate-900/90 p-1">
            <button
              type="button"
              onClick={() => setWorkspaceTab('photo')}
              className={`flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-xs font-semibold transition ${
                workspaceTab === 'photo'
                  ? 'bg-slate-700 text-white'
                  : 'text-slate-400 hover:bg-slate-800 hover:text-slate-200'
              }`}
            >
              <ImageIcon className="h-3.5 w-3.5 text-cyan-400" />
              <span>Nuotrauka → 3MF</span>
            </button>
            <button
              type="button"
              onClick={() => setWorkspaceTab('remap')}
              className={`flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-xs font-semibold transition ${
                workspaceTab === 'remap'
                  ? 'bg-amber-500 text-slate-950 shadow-sm shadow-amber-500/30'
                  : 'text-slate-400 hover:bg-slate-800 hover:text-slate-200'
              }`}
            >
              <FileBox className="h-3.5 w-3.5" />
              <span>3MF Spalvų Keitiklis</span>
            </button>
          </div>

          {/* Photo Mode Switcher & Export CTA (only shown on Photo tab) */}
          {workspaceTab === 'photo' && (
            <>
              <div className="flex items-center gap-1 rounded-xl border border-slate-800 bg-slate-900/80 p-1">
                {(Object.keys(MODE_META) as ConversionMode[]).map((m) => {
                  const Icon = MODE_META[m].icon;
                  const active = settings.mode === m;
                  return (
                    <button
                      key={m}
                      type="button"
                      onClick={() => handleModeChange(m)}
                      title={MODE_META[m].shortDesc}
                      className={`flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-xs font-medium transition ${
                        active
                          ? 'bg-cyan-500 text-slate-950 shadow-sm shadow-cyan-500/30'
                          : 'text-slate-300 hover:bg-slate-800 hover:text-white'
                      }`}
                    >
                      <Icon className="h-3.5 w-3.5" />
                      <span>{MODE_META[m].label}</span>
                    </button>
                  );
                })}
              </div>

              <div className="flex items-center gap-2">
                <div className="flex items-center rounded-lg border border-slate-800 bg-slate-900/80 p-0.5 text-xs">
                  <button
                    type="button"
                    onClick={() => setActiveView('3d')}
                    className={`flex items-center gap-1 rounded-md px-2.5 py-1 transition ${
                      activeView === '3d' ? 'bg-slate-700 text-white' : 'text-slate-400 hover:text-slate-200'
                    }`}
                  >
                    <Box className="h-3.5 w-3.5" />
                    <span>3D</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => setActiveView('2d')}
                    className={`flex items-center gap-1 rounded-md px-2.5 py-1 transition ${
                      activeView === '2d' ? 'bg-slate-700 text-white' : 'text-slate-400 hover:text-slate-200'
                    }`}
                  >
                    <Columns2 className="h-3.5 w-3.5" />
                    <span>2D</span>
                  </button>
                </div>

                <button
                  type="button"
                  disabled={!file || exporting || generating}
                  onClick={handleExport}
                  className="flex items-center gap-2 rounded-xl bg-gradient-to-r from-cyan-400 to-sky-500 px-4 py-2 text-xs font-bold text-slate-950 shadow-lg shadow-cyan-500/25 transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-45"
                >
                  <Download className="h-4 w-4" />
                  <span>{exporting ? 'Kuriama .3mf...' : 'Atsisiųsti .3mf'}</span>
                </button>
              </div>
            </>
          )}
        </div>
      </header>

      {/* Main Studio Workspace */}
      {workspaceTab === 'remap' ? (
        <ThreeMfRemapperView
          catalog={catalog}
          initialFile={pendingThreeMfFile}
          onInitialFileConsumed={() => setPendingThreeMfFile(null)}
        />
      ) : (
      <main className="mx-auto grid w-full max-w-[1680px] flex-1 grid-cols-1 gap-4 p-4 lg:grid-cols-[370px_1fr]">
        {/* Left Controls Sidebar */}
        <aside className="flex flex-col gap-3.5 lg:max-h-[calc(100vh-88px)] lg:overflow-y-auto lg:pr-1">
          <UploadDropzone
            fileName={file?.name ?? null}
            previewUrl={originalUrl}
            onFileSelected={handleFileSelected}
            onThreeMfSelected={(f) => {
              setPendingThreeMfFile(f);
              setWorkspaceTab('remap');
            }}
            onOpenRemapper={() => setWorkspaceTab('remap')}
            onInvalidFile={setError}
          />

          <FilamentPalettePanel
            mode={settings.mode}
            maxColors={settings.maxColors}
            filaments={settings.filaments}
            presets={presets}
            catalog={catalog}
            hasImage={Boolean(file)}
            analyzing={analyzing}
            onMaxColorsChange={(n) => patchSettings({ maxColors: n })}
            onFilamentsChange={(next) => patchSettings({ filaments: next })}
            onAutoExtract={handleAutoExtract}
            onApplyPreset={handleApplyPreset}
          />

          <GeometryControls settings={settings} onChange={patchSettings} />
        </aside>

        {/* Right Preview & Swap Schedule */}
        <section className="flex min-h-[540px] flex-col gap-3.5">
          {error && (
            <div className="flex items-center gap-2 rounded-xl border border-rose-500/40 bg-rose-950/40 px-3.5 py-2.5 text-xs text-rose-200">
              <AlertCircle className="h-4 w-4 shrink-0 text-rose-400" />
              <span>{error}</span>
            </div>
          )}

          {toast && (
            <div className="flex items-center gap-2 rounded-xl border border-emerald-500/40 bg-emerald-950/40 px-3.5 py-2.5 text-xs text-emerald-200">
              <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
              <span>{toast}</span>
            </div>
          )}

          {file && (
            <div className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-slate-800 bg-slate-900/70 px-3.5 py-2 text-xs">
              <span className="text-[11px] font-semibold text-slate-300">
                Greiti nuotraukos stiliai:
              </span>
              <div className="flex flex-wrap items-center gap-1.5">
                <button
                  type="button"
                  onClick={() => applyQuickPhotoStyle('bw2')}
                  className="rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-1 text-[11px] font-medium text-slate-200 hover:border-cyan-400 hover:text-cyan-200"
                >
                  2 sp. Grayscale (Juoda+Balta)
                </button>
                <button
                  type="button"
                  onClick={() => applyQuickPhotoStyle('bw4')}
                  className="rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-1 text-[11px] font-medium text-slate-200 hover:border-cyan-400 hover:text-cyan-200"
                >
                  4 sp. Grayscale (Ultra tonai)
                </button>
                <button
                  type="button"
                  onClick={() => applyQuickPhotoStyle('portrait4')}
                  className="rounded-lg border border-amber-500/50 bg-amber-500/15 px-2.5 py-1 text-[11px] font-semibold text-amber-200 hover:bg-amber-500/25"
                >
                  4 sp. Portretas (Juoda→Ruda→Smėlio→Balta)
                </button>
                <button
                  type="button"
                  onClick={() =>
                    patchSettings({
                      shape: 'Bookmark',
                      widthMm: 50,
                      baseThicknessMm: 0.4,
                      colorThicknessMm: settings.mode === 'HueForgeLayered' ? 1.28 : 0.48,
                      layerHeightMm: settings.mode === 'HueForgeLayered' ? 0.08 : 0.2,
                      firstLayerHeightMm: settings.mode === 'HueForgeLayered' ? 0.16 : 0.2,
                      gridResolution: 420,
                      keychainHole: true,
                      cropZoom: 1.0,
                      cropOffsetX: 0,
                      cropOffsetY: 0,
                    })
                  }
                  className={`rounded-lg border px-2.5 py-1 text-[11px] font-semibold transition ${
                    settings.shape === 'Bookmark'
                      ? 'border-emerald-400 bg-emerald-500/20 text-emerald-200'
                      : 'border-emerald-500/40 bg-emerald-500/10 text-emerald-200 hover:bg-emerald-500/20'
                  }`}
                >
                  Knygų skirtukas (50×150)
                </button>
                <button
                  type="button"
                  onClick={() =>
                    patchSettings({
                      shape: 'ChristmasOrnament',
                      widthMm: 85,
                      baseThicknessMm: settings.mode === 'HueForgeLayered' ? 0.56 : 0.8,
                      colorThicknessMm: settings.mode === 'HueForgeLayered' ? 1.92 : 0.6,
                      layerHeightMm: settings.mode === 'HueForgeLayered' ? 0.08 : 0.2,
                      firstLayerHeightMm: settings.mode === 'HueForgeLayered' ? 0.16 : 0.2,
                      gridResolution: 340,
                      keychainHole: false,
                      cropZoom: 1.0,
                      cropOffsetX: 0,
                      cropOffsetY: 0,
                    })
                  }
                  className={`rounded-lg border px-2.5 py-1 text-[11px] font-semibold transition ${
                    isOrnamentShape(settings.shape)
                      ? 'border-rose-400 bg-rose-500/25 text-rose-100'
                      : 'border-rose-500/40 bg-rose-500/10 text-rose-200 hover:bg-rose-500/20'
                  }`}
                >
                  Kalėdų žaisliukai (6 formos)
                </button>
                <button
                  type="button"
                  onClick={() => applyQuickPhotoStyle('flatDither4')}
                  className="rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-1 text-[11px] font-medium text-slate-200 hover:border-cyan-400 hover:text-cyan-200"
                >
                  4 sp. Flat + Taškavimas
                </button>
              </div>
            </div>
          )}

          <div className="flex-1">
            {activeView === '3d' ? (
              <Viewport3D preview={preview} loading={generating || analyzing} />
            ) : (
              <Preview2DCompare
                originalUrl={originalUrl}
                simulatedDataUrl={preview?.simulatedPreviewDataUrl ?? null}
                modeLabel={MODE_META[settings.mode].label}
              />
            )}
          </div>

          {preview && (
            <SwapSchedulePanel
              mode={settings.mode}
              layerHeightMm={settings.layerHeightMm}
              schedule={preview.swapSchedule}
              hueForgeSingleMesh={settings.hueForgeSingleMesh}
            />
          )}
        </section>
      </main>
      )}
    </div>
  );
}

function mergeExtractedIntoEnabledSlots(extracted: FilamentSlot[], current: FilamentSlot[]): FilamentSlot[] {
  let extIdx = 0;
  return current.slice(0, 4).map((slot, i) => {
    if (!slot.enabled || extIdx >= extracted.length) {
      return { ...slot, slotIndex: i + 1 };
    }
    const picked = extracted[extIdx++];
    const prevMat = slot.material ?? 'PLA';
    const td = prevMat === 'PETG'
      ? Math.round(Math.min(11, picked.transmissionDistanceMm * 1.45) * 10) / 10
      : picked.transmissionDistanceMm;
    return {
      ...picked,
      slotIndex: i + 1,
      material: prevMat,
      transmissionDistanceMm: td,
      enabled: true,
    };
  });
}

export default App;
