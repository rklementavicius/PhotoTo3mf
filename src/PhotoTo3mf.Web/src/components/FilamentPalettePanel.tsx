import { useMemo, useState } from 'react';
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  BookmarkCheck,
  BookmarkPlus,
  Palette,
  Sparkles,
  SwatchBook,
} from 'lucide-react';
import type {
  ConversionMode,
  FilamentCatalogItem,
  FilamentMaterial,
  FilamentPreset,
  FilamentSlot,
} from '../types/conversion';

interface FilamentPalettePanelProps {
  mode: ConversionMode;
  maxColors: number;
  filaments: FilamentSlot[];
  presets: FilamentPreset[];
  catalog: FilamentCatalogItem[];
  hasImage: boolean;
  analyzing: boolean;
  onMaxColorsChange: (count: number) => void;
  onFilamentsChange: (next: FilamentSlot[]) => void;
  onAutoExtract: () => void;
  onApplyPreset: (preset: FilamentPreset) => void;
}

const MATERIALS: FilamentMaterial[] = ['PLA', 'PLA Matte', 'PLA Silk', 'PETG'];
const STORAGE_KEY = 'phototo3mf_my_ace_pro_spools_v1';

function isPetg(mat?: string): boolean {
  return (mat ?? 'PLA').toUpperCase().startsWith('PETG');
}

function adjustTdForMaterial(td: number, fromMat: string | undefined, toMat: FilamentMaterial): number {
  const fromPetg = isPetg(fromMat);
  const toPetg = isPetg(toMat);
  if (fromPetg === toPetg) return td || 2.0;
  const scaled = toPetg ? (td || 2.0) * 1.45 : (td || 2.0) / 1.45;
  return Math.round(Math.max(0.3, Math.min(11, scaled)) * 10) / 10;
}

export function FilamentPalettePanel({
  mode,
  filaments,
  presets,
  catalog,
  hasImage,
  analyzing,
  onMaxColorsChange,
  onFilamentsChange,
  onAutoExtract,
  onApplyPreset,
}: FilamentPalettePanelProps) {
  const [openCatalogSlot, setOpenCatalogSlot] = useState<number | null>(null);
  const [catalogFilter, setCatalogFilter] = useState<'ALL' | FilamentMaterial>('ALL');
  const [savedNotice, setSavedNotice] = useState<string | null>(null);

  const isHueForge = mode === 'HueForgeLayered';
  const isRelief = mode === 'ReliefMultiColor';

  const enabledSlots = filaments.filter((s) => s.enabled);
  const enabledCount = enabledSlots.length;
  const hasPla = enabledSlots.some((s) => !isPetg(s.material));
  const hasPetg = enabledSlots.some((s) => isPetg(s.material));
  const mixedMaterialsWarning = hasPla && hasPetg;

  const hasAnyPlaInBox = filaments.some((s) => !isPetg(s.material));
  const hasAnyPetgInBox = filaments.some((s) => isPetg(s.material));

  const filteredCatalog = useMemo(() => {
    if (catalogFilter === 'ALL') return catalog;
    return catalog.filter((item) => item.material === catalogFilter);
  }, [catalog, catalogFilter]);

  const updateSlot = (index: number, patch: Partial<FilamentSlot>) => {
    const next = filaments.map((f, i) => (i === index ? { ...f, ...patch } : f));
    onFilamentsChange(next);
  };

  const toggleSlotEnabled = (index: number) => {
    const currentlyEnabled = filaments[index].enabled;
    // Always keep at least 1 active slot
    if (currentlyEnabled && enabledCount <= 1) return;
    const next = filaments.map((f, i) => (i === index ? { ...f, enabled: !f.enabled } : f));
    const nextEnabledCount = next.filter((f) => f.enabled).length;
    onFilamentsChange(next);
    onMaxColorsChange(nextEnabledCount);
  };

  const selectExactColorCount = (count: number) => {
    const next = filaments.map((f, i) => ({
      ...f,
      enabled: i < count,
    }));
    onFilamentsChange(next);
    onMaxColorsChange(count);
  };

  const enableOnlyMaterial = (kind: 'PLA' | 'PETG') => {
    const matching = filaments.filter((f) => (kind === 'PETG' ? isPetg(f.material) : !isPetg(f.material)));
    if (matching.length === 0) {
      // If user has no slots of that material yet, convert all active slots to that material
      const next = filaments.map((f) => ({
        ...f,
        material: kind as FilamentMaterial,
        transmissionDistanceMm: adjustTdForMaterial(f.transmissionDistanceMm, f.material, kind),
      }));
      onFilamentsChange(next);
      return;
    }

    const next = filaments.map((f) => ({
      ...f,
      enabled: kind === 'PETG' ? isPetg(f.material) : !isPetg(f.material),
    }));
    onFilamentsChange(next);
    onMaxColorsChange(matching.length);
  };

  const applyCatalogItem = (slotIdx: number, item: FilamentCatalogItem) => {
    updateSlot(slotIdx, {
      name: item.name,
      material: item.material,
      hexColor: item.hexColor,
      transmissionDistanceMm: item.transmissionDistanceMm,
      enabled: true,
    });
    setOpenCatalogSlot(null);
  };

  const moveSlot = (index: number, dir: -1 | 1) => {
    const target = index + dir;
    if (target < 0 || target >= filaments.length) return;
    const next = [...filaments];
    const tmp = next[index];
    next[index] = next[target];
    next[target] = tmp;
    const reindexed = next.map((f, i) => ({
      ...f,
      slotIndex: i + 1,
      swapHeightMm: 0,
    }));
    onFilamentsChange(reindexed);
  };

  const saveMySpools = () => {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(filaments));
      setSavedNotice('Išsaugotos tavo 4 ACE Pro ritės!');
      window.setTimeout(() => setSavedNotice(null), 2500);
    } catch {
      // ignore storage errors
    }
  };

  const loadMySpools = () => {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) {
        setSavedNotice('Dar nėra išsaugotų ričių.');
        window.setTimeout(() => setSavedNotice(null), 2500);
        return;
      }
      const parsed = JSON.parse(raw) as Partial<FilamentSlot>[];
      if (Array.isArray(parsed) && parsed.length > 0) {
        const sanitized: FilamentSlot[] = parsed.slice(0, 4).map((s, idx) => ({
          slotIndex: idx + 1,
          name: typeof s.name === 'string' && s.name.trim() ? s.name : `Spalva ${idx + 1}`,
          material: MATERIALS.includes(s.material as FilamentMaterial) ? (s.material as FilamentMaterial) : 'PLA',
          hexColor: typeof s.hexColor === 'string' && s.hexColor.startsWith('#') ? s.hexColor : '#FFFFFF',
          transmissionDistanceMm: typeof s.transmissionDistanceMm === 'number' ? s.transmissionDistanceMm : 2.5,
          swapHeightMm: typeof s.swapHeightMm === 'number' ? s.swapHeightMm : 0,
          reliefHeightMm: typeof s.reliefHeightMm === 'number' ? s.reliefHeightMm : 0.6,
          enabled: s.enabled !== false,
        }));
        while (sanitized.length < 4) {
          const i = sanitized.length;
          sanitized.push({
            slotIndex: i + 1,
            name: `Spalva ${i + 1}`,
            material: 'PLA',
            hexColor: '#F8FAFC',
            transmissionDistanceMm: 3.0,
            swapHeightMm: 0,
            reliefHeightMm: 0.6,
            enabled: false,
          });
        }
        onFilamentsChange(sanitized);
        onMaxColorsChange(Math.max(1, sanitized.filter((s) => s.enabled).length));
        setSavedNotice('Įkeltos tavo ACE Pro ritės!');
        window.setTimeout(() => setSavedNotice(null), 2500);
      }
    } catch {
      // ignore
    }
  };

  return (
    <div className="space-y-3 rounded-xl border border-slate-800 bg-slate-900/60 p-3.5">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <Palette className="h-4 w-4 text-cyan-400" />
          <h3 className="text-xs font-semibold tracking-wider text-slate-200 uppercase">
            ACE Pro Spalvos ({enabledCount}/4)
          </h3>
        </div>

        {/* 1-4 color count quick selector */}
        <div className="flex items-center gap-1 rounded-lg border border-slate-800 bg-slate-950 p-0.5" title="Pasirink kiek spalvų naudoti (1–4)">
          {[1, 2, 3, 4].map((n) => (
            <button
              key={n}
              type="button"
              onClick={() => selectExactColorCount(n)}
              className={`rounded-md px-2 py-0.5 text-xs font-semibold transition ${
                enabledCount === n
                  ? 'bg-cyan-500 text-slate-950'
                  : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              {n}
            </button>
          ))}
        </div>
      </div>

      {/* Quick Material Filter (Tik PLA / Tik PETG) + Save/Load My ACE Pro Spools */}
      <div className="flex flex-wrap items-center justify-between gap-1.5">
        <div className="flex items-center gap-1 rounded-lg border border-slate-800 bg-slate-950 p-0.5 text-[11px]">
          <button
            type="button"
            onClick={() => enableOnlyMaterial('PLA')}
            className={`rounded-md px-2 py-1 font-semibold transition ${
              hasPla && !hasPetg
                ? 'bg-cyan-500/20 text-cyan-300'
                : 'text-slate-400 hover:text-slate-200'
            }`}
            title={hasAnyPlaInBox ? 'Naudoti tik PLA slotus' : 'Perjungti visus slotus į PLA'}
          >
            {hasAnyPlaInBox && hasAnyPetgInBox ? 'Tik PLA' : 'PLA'}
          </button>
          <button
            type="button"
            onClick={() => enableOnlyMaterial('PETG')}
            className={`rounded-md px-2 py-1 font-semibold transition ${
              hasPetg && !hasPla
                ? 'bg-emerald-500/20 text-emerald-300'
                : 'text-slate-400 hover:text-slate-200'
            }`}
            title={hasAnyPetgInBox ? 'Naudoti tik PETG slotus' : 'Perjungti visus slotus į PETG'}
          >
            {hasAnyPlaInBox && hasAnyPetgInBox ? 'Tik PETG' : 'PETG'}
          </button>
          <button
            type="button"
            onClick={() => selectExactColorCount(4)}
            className={`rounded-md px-2 py-1 font-semibold transition ${
              enabledCount === 4
                ? 'bg-slate-700 text-white'
                : 'text-slate-400 hover:text-slate-200'
            }`}
            title="Įjungti visus 4 slotus"
          >
            Visi 4
          </button>
        </div>

        <div className="flex items-center gap-1">
          <button
            type="button"
            onClick={saveMySpools}
            className="flex items-center gap-1 rounded-md border border-slate-800 bg-slate-950 px-2 py-1 text-[11px] text-slate-300 hover:border-cyan-500/50 hover:text-cyan-200"
            title="Išsaugoti šias 4 ACE Pro rites naršyklėje"
          >
            <BookmarkPlus className="h-3 w-3" />
            <span>Išsaugoti</span>
          </button>
          <button
            type="button"
            onClick={loadMySpools}
            className="flex items-center gap-1 rounded-md border border-slate-800 bg-slate-950 px-2 py-1 text-[11px] text-slate-300 hover:border-cyan-500/50 hover:text-cyan-200"
            title="Įkelti išsaugotas savo ACE Pro rites"
          >
            <BookmarkCheck className="h-3 w-3" />
            <span>Mano</span>
          </button>
        </div>
      </div>

      {savedNotice && (
        <div className="rounded-lg border border-cyan-500/30 bg-cyan-950/30 px-2.5 py-1 text-[11px] text-cyan-200">
          {savedNotice}
        </div>
      )}

      {/* Auto-extract & Preset bar */}
      <div className="flex flex-col gap-2 sm:flex-row">
        <button
          type="button"
          disabled={!hasImage || analyzing}
          onClick={onAutoExtract}
          className="flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-cyan-500/40 bg-cyan-500/10 px-3 py-1.5 text-xs font-medium text-cyan-200 transition hover:bg-cyan-500/20 disabled:cursor-not-allowed disabled:opacity-45"
        >
          <Sparkles className="h-3.5 w-3.5" />
          <span>{analyzing ? 'Analizuojama...' : `Auto ${enabledCount} sp. iš foto`}</span>
        </button>

        <select
          aria-label="Pasirinkti spalvų rinkinį"
          defaultValue=""
          onChange={(e) => {
            const preset = presets.find((p) => p.id === e.target.value);
            if (preset) onApplyPreset(preset);
            e.target.value = '';
          }}
          className="flex-1 rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-1.5 text-xs text-slate-200 focus:border-cyan-500 focus:outline-none"
        >
          <option value="" disabled>
            Rinkiniai (PLA / PETG)...
          </option>
          {presets.map((p) => (
            <option key={p.id} value={p.id}>
              [{p.material}] {p.name}
            </option>
          ))}
        </select>
      </div>

      {/* Mixed PLA + PETG warning */}
      {mixedMaterialsWarning && (
        <div className="flex items-start gap-2 rounded-lg border border-amber-500/40 bg-amber-950/30 px-2.5 py-2 text-[11px] text-amber-200">
          <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-amber-400" />
          <div className="flex-1">
            <span>
              Įjungti kartu <strong>PLA</strong> ir <strong>PETG</strong> — šios medžiagos prastai sulimpa spausdinant kartu!
              Paspausk <strong>Tik PLA</strong> arba <strong>Tik PETG</strong> viršuje.
            </span>
          </div>
        </div>
      )}

      {isHueForge && (
        <p className="text-[11px] leading-relaxed text-slate-400">
          Pažymėk norimus ACE Pro slotus (1–4). HueForge sluoksniuoja įjungtus slotus iš viršaus žemyn: nuo{' '}
          <strong className="text-slate-200">tamsiausios apačioje</strong> iki <strong className="text-slate-200">šviesiausios viršuje</strong>.
        </p>
      )}

      {/* All 4 ACE Pro Slots — each individually toggleable ON/OFF while keeping its real ACE Pro Slot #1..#4! */}
      <div className="space-y-2">
        {filaments.slice(0, 4).map((slot, idx) => {
          const catalogOpen = openCatalogSlot === idx;
          const active = slot.enabled;

          return (
            <div
              key={slot.slotIndex}
              className={`rounded-lg border p-2.5 transition ${
                active
                  ? 'border-slate-800/90 bg-slate-950/80 hover:border-slate-700'
                  : 'border-slate-800/40 bg-slate-950/30 opacity-55 hover:opacity-80'
              }`}
            >
              <div className="flex items-center gap-1.5">
                {/* Enable/Disable Slot Toggle */}
                <input
                  type="checkbox"
                  checked={active}
                  onChange={() => toggleSlotEnabled(idx)}
                  disabled={active && enabledCount <= 1}
                  title={active ? 'Išjungti šį ACE Pro slotą' : 'Įjungti šį ACE Pro slotą'}
                  className="h-3.5 w-3.5 shrink-0 cursor-pointer rounded border-slate-600 bg-slate-900 accent-cyan-400"
                />

                {/* Slot Badge matching Anycubic Slicer Next colored square */}
                <span
                  className="flex h-6 w-6 shrink-0 items-center justify-center rounded border border-white/20 text-[11px] font-bold shadow-inner"
                  style={{
                    backgroundColor: slot.hexColor,
                    color: getContrastText(slot.hexColor),
                  }}
                  title={`ACE Pro Slot ${slot.slotIndex}`}
                >
                  {slot.slotIndex}
                </span>

                <input
                  type="color"
                  value={slot.hexColor}
                  onChange={(e) => updateSlot(idx, { hexColor: e.target.value.toUpperCase() })}
                  className="h-7 w-7 shrink-0 cursor-pointer rounded border border-slate-700 bg-transparent p-0.5"
                  title="Laisvas HEX spalvos parinkiklis"
                />

                <button
                  type="button"
                  onClick={() => {
                    if (catalogOpen) {
                      setOpenCatalogSlot(null);
                    } else {
                      setCatalogFilter(slot.material);
                      setOpenCatalogSlot(idx);
                    }
                  }}
                  className={`flex h-7 shrink-0 items-center gap-1 rounded border px-1.5 text-[11px] font-medium transition ${
                    catalogOpen
                      ? 'border-cyan-400 bg-cyan-500/20 text-cyan-200'
                      : 'border-slate-700 bg-slate-900 text-slate-300 hover:border-cyan-500/50 hover:text-white'
                  }`}
                  title="Pasirinkti iš 44 PLA / PETG spalvų katalogo"
                >
                  <SwatchBook className="h-3.5 w-3.5" />
                </button>

                <input
                  type="text"
                  value={slot.name}
                  onChange={(e) => updateSlot(idx, { name: e.target.value })}
                  className="min-w-0 flex-1 rounded border border-slate-800 bg-slate-900 px-2 py-1 text-xs text-slate-100 focus:border-cyan-500 focus:outline-none"
                />

                <select
                  aria-label="Medžiaga"
                  value={slot.material}
                  onChange={(e) => {
                    const nextMat = e.target.value as FilamentMaterial;
                    updateSlot(idx, {
                      material: nextMat,
                      transmissionDistanceMm: adjustTdForMaterial(slot.transmissionDistanceMm, slot.material, nextMat),
                    });
                  }}
                  className={`shrink-0 rounded border px-1.5 py-1 text-[10px] font-bold focus:outline-none ${
                    isPetg(slot.material)
                      ? 'border-emerald-500/40 bg-emerald-950/40 text-emerald-300'
                      : 'border-slate-700 bg-slate-900 text-cyan-200'
                  }`}
                >
                  {MATERIALS.map((m) => (
                    <option key={m} value={m} className="bg-slate-950 text-slate-100">
                      {m}
                    </option>
                  ))}
                </select>

                <div className="flex items-center">
                  <button
                    type="button"
                    disabled={idx === 0}
                    onClick={() => moveSlot(idx, -1)}
                    className="rounded p-0.5 text-slate-400 hover:bg-slate-800 hover:text-white disabled:opacity-25"
                    title="Perkelti aukščiau"
                  >
                    <ArrowUp className="h-3.5 w-3.5" />
                  </button>
                  <button
                    type="button"
                    disabled={idx === 3}
                    onClick={() => moveSlot(idx, 1)}
                    className="rounded p-0.5 text-slate-400 hover:bg-slate-800 hover:text-white disabled:opacity-25"
                    title="Perkelti žemiau"
                  >
                    <ArrowDown className="h-3.5 w-3.5" />
                  </button>
                </div>
              </div>

              {/* Inline PLA / PETG Swatch Picker */}
              {catalogOpen && (
                <div className="mt-2.5 space-y-2 rounded-lg border border-cyan-500/30 bg-slate-900/95 p-2.5">
                  <div className="flex flex-wrap items-center justify-between gap-1">
                    <div className="flex flex-wrap gap-1">
                      {(['ALL', ...MATERIALS] as const).map((mat) => (
                        <button
                          key={mat}
                          type="button"
                          onClick={() => setCatalogFilter(mat)}
                          className={`rounded px-2 py-0.5 text-[10px] font-semibold transition ${
                            catalogFilter === mat
                              ? mat === 'PETG'
                                ? 'bg-emerald-500 text-slate-950'
                                : 'bg-cyan-500 text-slate-950'
                              : 'bg-slate-800 text-slate-300 hover:bg-slate-700'
                          }`}
                        >
                          {mat === 'ALL' ? 'Visi' : mat}
                        </button>
                      ))}
                    </div>
                    <span className="text-[10px] text-slate-400">{filteredCatalog.length} sp.</span>
                  </div>

                  <div className="grid max-h-40 grid-cols-7 gap-1.5 overflow-y-auto pr-0.5">
                    {filteredCatalog.map((item) => {
                      const selected =
                        item.hexColor.toUpperCase() === slot.hexColor.toUpperCase() &&
                        item.material === slot.material;
                      return (
                        <button
                          key={item.id}
                          type="button"
                          onClick={() => applyCatalogItem(idx, item)}
                          title={`${item.name} (${item.material}) · ${item.hexColor} · TD ${item.transmissionDistanceMm} mm`}
                          className={`group relative flex h-7 w-full items-center justify-center rounded-md border transition hover:scale-110 ${
                            selected
                              ? 'border-cyan-300 ring-2 ring-cyan-400/60'
                              : 'border-white/20 hover:border-white/70'
                          }`}
                          style={{ backgroundColor: item.hexColor }}
                        >
                          {item.material === 'PETG' && (
                            <span className="rounded bg-black/55 px-1 text-[8px] font-bold text-emerald-200">
                              P
                            </span>
                          )}
                          {item.material === 'PLA Silk' && (
                            <span className="rounded bg-black/55 px-1 text-[8px] font-bold text-amber-200">
                              S
                            </span>
                          )}
                        </button>
                      );
                    })}
                  </div>
                </div>
              )}

              {/* Mode-specific filament tuning (only when enabled) */}
              {active && isHueForge && (
                <div className="mt-2 grid grid-cols-2 gap-2 border-t border-slate-800/70 pt-2 text-[11px]">
                  <label className="flex flex-col gap-1 text-slate-400">
                    <span className="flex justify-between">
                      <span>TD (permat.)</span>
                      <span className="font-mono text-cyan-300">{slot.transmissionDistanceMm.toFixed(1)} mm</span>
                    </span>
                    <input
                      type="range"
                      min={0.3}
                      max={11.0}
                      step={0.1}
                      value={slot.transmissionDistanceMm}
                      onChange={(e) => updateSlot(idx, { transmissionDistanceMm: Number(e.target.value) })}
                    />
                  </label>

                  <label className="flex flex-col gap-1 text-slate-400">
                    <span className="flex justify-between">
                      <span>{enabledSlots[0]?.slotIndex === slot.slotIndex ? 'Pagrindas' : 'Keitimas nuo Z'}</span>
                      <span className="font-mono text-amber-300">
                        {enabledSlots[0]?.slotIndex === slot.slotIndex
                          ? '0.00 mm'
                          : slot.swapHeightMm > 0
                            ? `${slot.swapHeightMm.toFixed(2)} mm`
                            : 'Auto'}
                      </span>
                    </span>
                    <input
                      type="range"
                      disabled={enabledSlots[0]?.slotIndex === slot.slotIndex}
                      min={0}
                      max={3.2}
                      step={0.08}
                      value={enabledSlots[0]?.slotIndex === slot.slotIndex ? 0 : slot.swapHeightMm}
                      onChange={(e) => updateSlot(idx, { swapHeightMm: Number(e.target.value) })}
                    />
                  </label>
                </div>
              )}

              {active && isRelief && (
                <div className="mt-2 border-t border-slate-800/70 pt-2 text-[11px]">
                  <label className="flex flex-col gap-1 text-slate-400">
                    <span className="flex justify-between">
                      <span>Reljefo iškilimas virš pagrindo</span>
                      <span className="font-mono text-cyan-300">+{slot.reliefHeightMm.toFixed(2)} mm</span>
                    </span>
                    <input
                      type="range"
                      min={0.2}
                      max={2.4}
                      step={0.1}
                      value={slot.reliefHeightMm}
                      onChange={(e) => updateSlot(idx, { reliefHeightMm: Number(e.target.value) })}
                    />
                  </label>
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}

function getContrastText(hex: string): string {
  const clean = hex.replace('#', '');
  if (clean.length < 6) return '#ffffff';
  const r = parseInt(clean.slice(0, 2), 16);
  const g = parseInt(clean.slice(2, 4), 16);
  const b = parseInt(clean.slice(4, 6), 16);
  const lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
  return lum > 0.6 ? '#0f172a' : '#f8fafc';
}
