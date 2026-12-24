import { useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  ArrowRight,
  BookmarkCheck,
  CheckCircle2,
  Download,
  FileBox,
  Layers,
  Plus,
  SwatchBook,
  Trash2,
  Upload,
} from 'lucide-react';
import type {
  ConversionPreviewResult,
  FilamentCatalogItem,
  FilamentMaterial,
  FilamentSlot,
} from '../types/conversion';
import type {
  ThreeMfInspectResult,
  ThreeMfLayerSwapInfo,
  ThreeMfRemapSlotMapping,
} from '../types/remap';
import { downloadRemappedThreeMf, inspectThreeMf } from '../services/api';
import { Viewport3D } from './Viewport3D';

interface ThreeMfRemapperViewProps {
  catalog: FilamentCatalogItem[];
  initialFile?: File | null;
  onInitialFileConsumed?: () => void;
}

const MATERIALS: FilamentMaterial[] = ['PLA', 'PLA Matte', 'PLA Silk', 'PETG'];
const STORAGE_KEY = 'phototo3mf_my_ace_pro_spools_v1';

function normalizeMaterial(mat?: string): FilamentMaterial {
  if (!mat) return 'PLA';
  const upper = mat.toUpperCase();
  if (upper.includes('PETG')) return 'PETG';
  if (upper.includes('MATTE')) return 'PLA Matte';
  if (upper.includes('SILK')) return 'PLA Silk';
  return 'PLA';
}

export function ThreeMfRemapperView({
  catalog,
  initialFile,
  onInitialFileConsumed,
}: ThreeMfRemapperViewProps) {
  const inputRef = useRef<HTMLInputElement | null>(null);
  const [dragging, setDragging] = useState(false);

  const [file, setFile] = useState<File | null>(null);
  const [inspectData, setInspectData] = useState<ThreeMfInspectResult | null>(null);
  const [mappings, setMappings] = useState<ThreeMfRemapSlotMapping[]>([]);
  const [layerSwaps, setLayerSwaps] = useState<ThreeMfLayerSwapInfo[]>([]);
  const [paintZLayersOntoMesh, setPaintZLayersOntoMesh] = useState(true);
  const [stripPrinterProfile, setStripPrinterProfile] = useState(false);

  const [openCatalogIdx, setOpenCatalogIdx] = useState<number | null>(null);
  const [catalogFilter, setCatalogFilter] = useState<'ALL' | FilamentMaterial>('ALL');

  const [loading, setLoading] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [toast, setToast] = useState<string | null>(null);

  const filteredCatalog = useMemo(() => {
    if (catalogFilter === 'ALL') return catalog;
    return catalog.filter((c) => c.material === catalogFilter);
  }, [catalog, catalogFilter]);

  const hasPla = mappings.some((m) => !(m.targetMaterial ?? 'PLA').startsWith('PETG'));
  const hasPetg = mappings.some((m) => (m.targetMaterial ?? 'PLA').startsWith('PETG'));
  const mixedWarning = hasPla && hasPetg;

  const handleSelectFile = async (selected: File) => {
    if (!selected.name.toLowerCase().endsWith('.3mf')) {
      setError(`Failas „${selected.name}“ nėra .3mf failas.`);
      return;
    }

    setFile(selected);
    setLoading(true);
    setError(null);
    setOpenCatalogIdx(null);

    try {
      const info = await inspectThreeMf(selected);
      setInspectData(info);
      setMappings(
        info.slots.map((s) => ({
          sourceSlot: s.sourceSlot,
          targetSlot: Math.min(4, Math.max(1, s.sourceSlot)),
          targetHexColor: s.hexColor,
          targetMaterial: normalizeMaterial(s.material),
          targetName: s.name,
        })),
      );
      setLayerSwaps(info.layerSwaps.map((sw) => ({ ...sw })));
      setPaintZLayersOntoMesh(info.hasLayerSwaps);
      setStripPrinterProfile(false);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nepavyko nuskaityti .3mf failo.');
      setInspectData(null);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    if (initialFile) {
      handleSelectFile(initialFile);
      onInitialFileConsumed?.();
    }
  }, [initialFile]);

  const updateMapping = (idx: number, patch: Partial<ThreeMfRemapSlotMapping>) => {
    setMappings((prev) => {
      const next = prev.map((m, i) => (i === idx ? { ...m, ...patch } : m));
      const updated = next[idx];
      // Keep matching layerSwaps synced with the updated slot color / target extruder!
      if (updated) {
        setLayerSwaps((prevSwaps) =>
          prevSwaps.map((sw) => {
            const origSwap = inspectData?.layerSwaps.find((o) => Math.abs(o.topZMm - sw.topZMm) < 0.005);
            if (origSwap && origSwap.extruder === updated.sourceSlot) {
              return { ...sw, extruder: updated.targetSlot, hexColor: updated.targetHexColor };
            }
            return sw;
          }),
        );
      }
      return next;
    });
  };

  const applySavedAceProSpools = () => {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) {
        setToast('Pirmiausia išsaugok savo 4 ACE Pro spalvas skirtuke „Nuotrauka → 3MF“.');
        window.setTimeout(() => setToast(null), 3500);
        return;
      }
      const saved = JSON.parse(raw) as Partial<FilamentSlot>[];
      const activeSaved = saved.filter((s) => s.enabled !== false);
      if (activeSaved.length === 0) return;

      setMappings((prev) =>
        prev.map((m, i) => {
          const sp = activeSaved[i % activeSaved.length];
          return {
            ...m,
            targetSlot: typeof sp.slotIndex === 'number' ? sp.slotIndex : (i % 4) + 1,
            targetHexColor: sp.hexColor ?? m.targetHexColor,
            targetMaterial: normalizeMaterial(sp.material),
            targetName: sp.name ?? m.targetName,
          };
        }),
      );
      setLayerSwaps((prevSwaps) =>
        prevSwaps.map((sw) => {
          const origIdx = inspectData?.slots.findIndex((s) => s.sourceSlot === sw.extruder) ?? -1;
          if (origIdx >= 0) {
            const sp = activeSaved[origIdx % activeSaved.length];
            return {
              ...sw,
              extruder: typeof sp.slotIndex === 'number' ? sp.slotIndex : sw.extruder,
              hexColor: sp.hexColor ?? sw.hexColor,
            };
          }
          return sw;
        }),
      );
      setToast('Priskirtos tavo išsaugotos ACE Pro spalvos!');
      window.setTimeout(() => setToast(null), 3000);
    } catch {
      // ignore
    }
  };

  const addLayerSwap = () => {
    const maxZ = inspectData?.depthMm ?? 2.0;
    const lastZ = layerSwaps.length > 0 ? layerSwaps[layerSwaps.length - 1].topZMm : 0;
    const nextZ = Math.round(Math.min(maxZ - 0.08, lastZ + Math.max(0.4, maxZ * 0.35)) * 100) / 100;
    const nextSlot = Math.min(4, (layerSwaps.length % 4) + 2);
    const matched = mappings.find((m) => m.targetSlot === nextSlot);
    setLayerSwaps((prev) => [
      ...prev,
      {
        topZMm: Math.max(0.16, nextZ),
        extruder: nextSlot,
        hexColor: matched?.targetHexColor ?? '#F8FAFC',
      },
    ]);
    setPaintZLayersOntoMesh(true);
  };

  const handleExport = async () => {
    if (!file || !inspectData) return;
    setExporting(true);
    setError(null);

    try {
      // Build synced layerSwaps using current remapped colors/slots
      const syncedSwaps = layerSwaps.map((sw) => {
        const mapped = mappings.find((m) => m.targetSlot === sw.extruder);
        return {
          ...sw,
          hexColor: mapped?.targetHexColor ?? sw.hexColor,
        };
      });

      const outName = await downloadRemappedThreeMf(file, {
        slotMappings: mappings,
        layerSwaps: syncedSwaps.length > 0 ? syncedSwaps : undefined,
        paintZLayersOntoMesh,
        stripPrinterProfile,
      });
      setToast(`Atsisiųstas atnaujintas failas: ${outName}`);
      window.setTimeout(() => setToast(null), 4500);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nepavyko eksportuoti atnaujinto .3mf.');
    } finally {
      setExporting(false);
    }
  };

  // Build live-recolored ConversionPreviewResult for Viewport3D (instant 60fps updates without server round-trip!)
  const livePreview: ConversionPreviewResult | null = useMemo(() => {
    if (!inspectData) return null;
    const bySource = new Map(mappings.map((m) => [m.sourceSlot, m]));

    const remappedParts = inspectData.previewParts.map((part) => {
      const m = bySource.get(part.slotIndex);
      return {
        ...part,
        slotIndex: m?.targetSlot ?? part.slotIndex,
        hexColor: m?.targetHexColor ?? part.hexColor,
        material: m?.targetMaterial ?? part.material,
        name: m?.targetName ?? part.name,
      };
    });

    const uniqueTargetFilaments: FilamentSlot[] = [];
    const seen = new Set<number>();
    for (const m of mappings) {
      if (!seen.has(m.targetSlot)) {
        seen.add(m.targetSlot);
        uniqueTargetFilaments.push({
          slotIndex: m.targetSlot,
          name: m.targetName,
          material: m.targetMaterial,
          hexColor: m.targetHexColor,
          transmissionDistanceMm: 2.0,
          swapHeightMm: 0,
          reliefHeightMm: 0.6,
          enabled: true,
        });
      }
    }
    uniqueTargetFilaments.sort((a, b) => a.slotIndex - b.slotIndex);

    return {
      simulatedPreviewDataUrl: inspectData.thumbnailDataUrl ?? '',
      widthMm: inspectData.widthMm,
      heightMm: inspectData.heightMm,
      totalHeightMm: inspectData.depthMm,
      totalLayers: Math.max(1, Math.round(inspectData.depthMm / 0.08)),
      gridWidth: 0,
      gridHeight: 0,
      totalVertices: remappedParts.reduce((acc, p) => acc + p.vertexCount, 0),
      totalTriangles: inspectData.totalTriangles,
      allPartsWatertight: true,
      resolvedFilaments: uniqueTargetFilaments,
      swapSchedule: [],
      parts: remappedParts,
    };
  }, [inspectData, mappings]);

  return (
    <main className="mx-auto grid w-full max-w-[1680px] flex-1 grid-cols-1 gap-4 p-4 lg:grid-cols-[420px_1fr]">
      {/* Left Remapper Controls */}
      <aside className="flex flex-col gap-3.5 lg:max-h-[calc(100vh-88px)] lg:overflow-y-auto lg:pr-1">
        {/* .3mf Upload Dropzone */}
        <div
          onDragOver={(e) => {
            e.preventDefault();
            setDragging(true);
          }}
          onDragLeave={() => setDragging(false)}
          onDrop={(e) => {
            e.preventDefault();
            setDragging(false);
            const f = e.dataTransfer.files?.[0];
            if (f) handleSelectFile(f);
          }}
          onClick={() => inputRef.current?.click()}
          className={`group flex cursor-pointer items-center gap-3 rounded-xl border border-dashed p-3.5 transition ${
            dragging
              ? 'border-cyan-400 bg-cyan-500/15'
              : 'border-slate-700 bg-slate-900/70 hover:border-cyan-500/60 hover:bg-slate-900'
          }`}
        >
          <input
            ref={inputRef}
            type="file"
            accept=".3mf"
            className="hidden"
            onChange={(e) => {
              const f = e.target.files?.[0];
              if (f) handleSelectFile(f);
              e.target.value = '';
            }}
          />

          {inspectData?.thumbnailDataUrl ? (
            <img
              src={inspectData.thumbnailDataUrl}
              alt="3MF miniatiūra"
              className="h-12 w-12 shrink-0 rounded-lg border border-slate-700 bg-slate-950 object-contain"
            />
          ) : (
            <div className="flex h-12 w-12 shrink-0 items-center justify-center rounded-lg bg-slate-800 text-cyan-400 group-hover:bg-cyan-500/15">
              <FileBox className="h-5 w-5" />
            </div>
          )}

          <div className="min-w-0 flex-1">
            <div className="truncate text-xs font-semibold text-slate-100">
              {file?.name ?? 'Įkelk esamą .3mf failą (MakerWorld / HueForge / kt.)'}
            </div>
            <div className="text-[11px] text-slate-400">
              {inspectData
                ? `${inspectData.detectedFormat} · ${inspectData.widthMm}×${inspectData.heightMm}×${inspectData.depthMm} mm`
                : 'Nutempk .3mf čia arba paspausk, kad pasirinktum'}
            </div>
          </div>

          <Upload className="h-4 w-4 shrink-0 text-slate-500 group-hover:text-cyan-400" />
        </div>

        {/* Detected Slots -> Target ACE Pro Remapping */}
        {inspectData && (
          <div className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-3.5">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                <Layers className="h-4 w-4 text-cyan-400" />
                <h3 className="text-xs font-semibold tracking-wider text-slate-200 uppercase">
                  Spalvų perpriskyrimas (Remap)
                </h3>
              </div>

              <button
                type="button"
                onClick={applySavedAceProSpools}
                className="flex items-center gap-1 rounded-md border border-slate-700 bg-slate-950 px-2 py-1 text-[11px] text-cyan-200 hover:border-cyan-500/60"
                title="Priskirti savo išsaugotas ACE Pro spalvas"
              >
                <BookmarkCheck className="h-3.5 w-3.5" />
                <span>Mano ACE Pro</span>
              </button>
            </div>

            {mixedWarning && (
              <div className="flex items-start gap-2 rounded-lg border border-amber-500/40 bg-amber-950/30 px-2.5 py-2 text-[11px] text-amber-200">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-amber-400" />
                <span>Sumaišyti PLA ir PETG — patikrink, ar visos spalvos tos pačios medžiagos!</span>
              </div>
            )}

            <div className="space-y-2.5">
              {mappings.map((m, idx) => {
                const orig = inspectData.slots[idx];
                const catalogOpen = openCatalogIdx === idx;

                return (
                  <div
                    key={m.sourceSlot}
                    className="rounded-lg border border-slate-800 bg-slate-950/80 p-2.5"
                  >
                    {/* Original -> Target Row */}
                    <div className="mb-2 flex items-center justify-between gap-2 text-[11px]">
                      <div className="flex min-w-0 items-center gap-1.5">
                        <span
                          className="h-4 w-4 shrink-0 rounded border border-white/25"
                          style={{ backgroundColor: orig?.hexColor ?? '#888' }}
                        />
                        <span className="truncate font-medium text-slate-300">
                          Orig #{m.sourceSlot}
                        </span>
                        <span className="truncate text-[10px] text-slate-500">
                          ({orig?.usageSummary})
                        </span>
                      </div>

                      <div className="flex shrink-0 items-center gap-1 text-cyan-300">
                        <ArrowRight className="h-3 w-3" />
                        <span className="text-[10px] text-slate-400">ACE Slot:</span>
                        <select
                          aria-label="Naujas ACE Pro slotas"
                          value={m.targetSlot}
                          onChange={(e) => updateMapping(idx, { targetSlot: Number(e.target.value) })}
                          className="rounded border border-cyan-500/40 bg-slate-900 px-1.5 py-0.5 text-xs font-bold text-cyan-200"
                        >
                          {[1, 2, 3, 4].map((slot) => (
                            <option key={slot} value={slot}>
                              #{slot}
                            </option>
                          ))}
                        </select>
                      </div>
                    </div>

                    {/* Color + Catalog + Name + PLA/PETG */}
                    <div className="flex items-center gap-1.5">
                      <input
                        type="color"
                        value={m.targetHexColor}
                        onChange={(e) => updateMapping(idx, { targetHexColor: e.target.value.toUpperCase() })}
                        className="h-7 w-8 shrink-0 cursor-pointer rounded border border-slate-700 bg-transparent p-0.5"
                      />

                      <button
                        type="button"
                        onClick={() => {
                          if (catalogOpen) {
                            setOpenCatalogIdx(null);
                          } else {
                            setCatalogFilter(m.targetMaterial);
                            setOpenCatalogIdx(idx);
                          }
                        }}
                        className={`flex h-7 shrink-0 items-center rounded border px-1.5 transition ${
                          catalogOpen
                            ? 'border-cyan-400 bg-cyan-500/20 text-cyan-200'
                            : 'border-slate-700 bg-slate-900 text-slate-300 hover:border-cyan-500/50'
                        }`}
                        title="Pasirinkti spalvą iš PLA / PETG katalogo"
                      >
                        <SwatchBook className="h-3.5 w-3.5" />
                      </button>

                      <input
                        type="text"
                        value={m.targetName}
                        onChange={(e) => updateMapping(idx, { targetName: e.target.value })}
                        className="min-w-0 flex-1 rounded border border-slate-800 bg-slate-900 px-2 py-1 text-xs text-slate-100 focus:border-cyan-500 focus:outline-none"
                      />

                      <select
                        value={m.targetMaterial}
                        onChange={(e) => updateMapping(idx, { targetMaterial: e.target.value as FilamentMaterial })}
                        className={`shrink-0 rounded border px-1.5 py-1 text-[10px] font-bold ${
                          m.targetMaterial.startsWith('PETG')
                            ? 'border-emerald-500/40 bg-emerald-950/40 text-emerald-300'
                            : 'border-slate-700 bg-slate-900 text-cyan-200'
                        }`}
                      >
                        {MATERIALS.map((mat) => (
                          <option key={mat} value={mat} className="bg-slate-950 text-slate-100">
                            {mat}
                          </option>
                        ))}
                      </select>
                    </div>

                    {catalogOpen && (
                      <div className="mt-2 space-y-2 rounded-lg border border-cyan-500/30 bg-slate-900 p-2">
                        <div className="flex flex-wrap gap-1">
                          {(['ALL', ...MATERIALS] as const).map((mat) => (
                            <button
                              key={mat}
                              type="button"
                              onClick={() => setCatalogFilter(mat)}
                              className={`rounded px-2 py-0.5 text-[10px] font-semibold ${
                                catalogFilter === mat
                                  ? mat === 'PETG'
                                    ? 'bg-emerald-500 text-slate-950'
                                    : 'bg-cyan-500 text-slate-950'
                                  : 'bg-slate-800 text-slate-300'
                              }`}
                            >
                              {mat === 'ALL' ? 'Visi' : mat}
                            </button>
                          ))}
                        </div>
                        <div className="grid max-h-36 grid-cols-7 gap-1.5 overflow-y-auto">
                          {filteredCatalog.map((item) => (
                            <button
                              key={item.id}
                              type="button"
                              onClick={() => {
                                updateMapping(idx, {
                                  targetHexColor: item.hexColor,
                                  targetMaterial: item.material,
                                  targetName: item.name,
                                });
                                setOpenCatalogIdx(null);
                              }}
                              title={`${item.name} (${item.material})`}
                              className="flex h-7 w-full items-center justify-center rounded border border-white/20 hover:scale-110 hover:border-white"
                              style={{ backgroundColor: item.hexColor }}
                            >
                              {item.material === 'PETG' && (
                                <span className="rounded bg-black/55 px-1 text-[8px] font-bold text-emerald-200">
                                  P
                                </span>
                              )}
                            </button>
                          ))}
                        </div>
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          </div>
        )}

        {/* Z-Layer Swaps Editor (HueForge / Add Color Change at Height) */}
        {inspectData && (
          <div className="space-y-2.5 rounded-xl border border-slate-800 bg-slate-900/60 p-3.5 text-xs">
            <div className="flex items-center justify-between">
              <span className="font-semibold tracking-wider text-slate-200 uppercase">
                Z-Aukščio Spalvų Keitimai
              </span>
              <button
                type="button"
                onClick={addLayerSwap}
                className="flex items-center gap-1 rounded-md border border-cyan-500/40 bg-cyan-500/10 px-2 py-1 text-[11px] font-medium text-cyan-200 hover:bg-cyan-500/20"
              >
                <Plus className="h-3 w-3" />
                <span>Pridėti Z-keitimą</span>
              </button>
            </div>

            {layerSwaps.length === 0 ? (
              <p className="text-[11px] text-slate-400">
                Šiame faile Z-keitimų nėra (spalvos priskirtos dalims arba nuspalvintiems plotams). Gali pridėti Z-keitimą aukščiau.
              </p>
            ) : (
              <div className="space-y-1.5">
                {layerSwaps.map((sw, i) => (
                  <div
                    key={i}
                    className="flex items-center gap-2 rounded-lg border border-slate-800 bg-slate-950/75 px-2.5 py-1.5 text-[11px]"
                  >
                    <span className="text-slate-400">Nuo Z:</span>
                    <input
                      type="number"
                      step={0.04}
                      min={0.08}
                      max={Math.max(10, inspectData.depthMm)}
                      value={sw.topZMm}
                      onChange={(e) => {
                        const val = Number(e.target.value);
                        setLayerSwaps((prev) => prev.map((x, idx) => (idx === i ? { ...x, topZMm: val } : x)));
                      }}
                      className="w-16 rounded border border-slate-700 bg-slate-900 px-1.5 py-0.5 font-mono text-cyan-300"
                    />
                    <span className="text-slate-500">mm →</span>
                    <select
                      value={sw.extruder}
                      onChange={(e) => {
                        const ext = Number(e.target.value);
                        const matched = mappings.find((m) => m.targetSlot === ext);
                        setLayerSwaps((prev) =>
                          prev.map((x, idx) =>
                            idx === i ? { ...x, extruder: ext, hexColor: matched?.targetHexColor ?? x.hexColor } : x,
                          ),
                        );
                      }}
                      className="rounded border border-slate-700 bg-slate-900 px-1.5 py-0.5 font-bold text-amber-300"
                    >
                      {[1, 2, 3, 4].map((slot) => (
                        <option key={slot} value={slot}>
                          Slot #{slot}
                        </option>
                      ))}
                    </select>
                    <span
                      className="h-4 w-4 rounded border border-white/25"
                      style={{ backgroundColor: sw.hexColor }}
                    />
                    <button
                      type="button"
                      onClick={() => setLayerSwaps((prev) => prev.filter((_, idx) => idx !== i))}
                      className="ml-auto rounded p-1 text-slate-500 hover:bg-slate-800 hover:text-rose-400"
                      title="Pašalinti Z-keitimą"
                    >
                      <Trash2 className="h-3.5 w-3.5" />
                    </button>
                  </div>
                ))}
              </div>
            )}

            {/* Anycubic Slicer Next compatibility options */}
            <div className="space-y-2 border-t border-slate-800 pt-2.5 text-[11px] text-slate-300">
              {layerSwaps.length > 0 && (
                <label className="flex items-start gap-2">
                  <input
                    type="checkbox"
                    checked={paintZLayersOntoMesh}
                    onChange={(e) => setPaintZLayersOntoMesh(e.target.checked)}
                    className="mt-0.5 rounded border-slate-700 bg-slate-900 accent-cyan-400"
                  />
                  <span>
                    <strong className="text-cyan-200">Nuspalvinti Z-sluoksnius tiesiai ant 3D modelio</strong> — kad
                    Anycubic Slicer Next iškart rodytų spalvas <em>Prepare</em> lange (ne tik po Slice)!
                  </span>
                </label>
              )}

              {inspectData.hasProjectSettings && (
                <label className="flex items-start gap-2">
                  <input
                    type="checkbox"
                    checked={stripPrinterProfile}
                    onChange={(e) => setStripPrinterProfile(e.target.checked)}
                    className="mt-0.5 rounded border-slate-700 bg-slate-900 accent-cyan-400"
                  />
                  <span>
                    Nuimti originalų spausdintuvo profilį (pvz. Bambu A1), kad neperrašytų tavo Kobra 3 profilio
                  </span>
                </label>
              )}
            </div>

            <button
              type="button"
              disabled={!file || exporting || loading}
              onClick={handleExport}
              className="mt-2 flex w-full items-center justify-center gap-2 rounded-xl bg-gradient-to-r from-cyan-400 to-sky-500 px-4 py-2.5 text-xs font-bold text-slate-950 shadow-lg shadow-cyan-500/25 transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-45"
            >
              <Download className="h-4 w-4" />
              <span>{exporting ? 'Perrašomas .3mf...' : 'Atsisiųsti atnaujintą .3mf'}</span>
            </button>
          </div>
        )}
      </aside>

      {/* Right Live 3D Remapped Preview */}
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

        <div className="flex-1">
          <Viewport3D preview={livePreview} loading={loading} />
        </div>
      </section>
    </main>
  );
}
