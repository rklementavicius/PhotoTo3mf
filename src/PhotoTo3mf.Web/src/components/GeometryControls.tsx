import { SlidersHorizontal } from 'lucide-react';
import {
  ORNAMENT_SHAPES,
  isOrnamentShape,
  type ConversionSettings,
  type DitheringMode,
  type HueForgeMappingMode,
  type ShapeFrame,
} from '../types/conversion';

interface GeometryControlsProps {
  settings: ConversionSettings;
  onChange: (patch: Partial<ConversionSettings>) => void;
}

export function GeometryControls({ settings, onChange }: GeometryControlsProps) {
  const isHueForge = settings.mode === 'HueForgeLayered';
  const mmPerPixel = settings.widthMm / Math.max(1, settings.gridResolution);

  const applyNozzlePreset = (targetMmPerPx: number) => {
    const res = Math.min(500, Math.max(80, Math.round(settings.widthMm / targetMmPerPx / 10) * 10));
    if (isHueForge) {
      onChange({
        gridResolution: res,
        layerHeightMm: targetMmPerPx <= 0.22 ? 0.06 : 0.08,
        firstLayerHeightMm: 0.16,
        sharpness: Math.max(settings.sharpness, 0.45),
        localContrast: Math.max(settings.localContrast, 0.3),
        heightSmoothing: 0.3,
      });
    } else {
      onChange({
        gridResolution: res,
        sharpness: Math.max(settings.sharpness, 0.45),
        localContrast: Math.max(settings.localContrast, 0.25),
      });
    }
  };

  const nozzleQualityBadge =
    mmPerPixel <= 0.24
      ? { text: `${mmPerPixel.toFixed(2)} mm/px · Ultra 0.4mm`, cls: 'text-emerald-300 bg-emerald-500/15 border-emerald-500/30' }
      : mmPerPixel <= 0.36
        ? { text: `${mmPerPixel.toFixed(2)} mm/px · HD 0.4mm`, cls: 'text-cyan-300 bg-cyan-500/15 border-cyan-500/30' }
        : { text: `${mmPerPixel.toFixed(2)} mm/px · Standartas`, cls: 'text-amber-300 bg-amber-500/15 border-amber-500/30' };

  return (
    <div className="space-y-3.5 rounded-xl border border-slate-800 bg-slate-900/60 p-3.5">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <SlidersHorizontal className="h-4 w-4 text-cyan-400" />
          <h3 className="text-xs font-semibold tracking-wider text-slate-200 uppercase">
            Geometrija & 0.4 mm Detalumas
          </h3>
        </div>
        <span className={`rounded border px-1.5 py-0.5 font-mono text-[10px] font-semibold ${nozzleQualityBadge.cls}`}>
          {nozzleQualityBadge.text}
        </span>
      </div>

      {/* Quick 0.4mm Nozzle Detail Presets */}
      <div className="grid grid-cols-3 gap-1.5 text-[11px]">
        <button
          type="button"
          onClick={() => applyNozzlePreset(0.45)}
          className="rounded-lg border border-slate-800 bg-slate-950 px-2 py-1 text-slate-300 transition hover:border-slate-600 hover:text-white"
        >
          Greitas (0.45mm)
        </button>
        <button
          type="button"
          onClick={() => applyNozzlePreset(0.28)}
          className="rounded-lg border border-cyan-500/40 bg-cyan-500/10 px-2 py-1 font-medium text-cyan-200 transition hover:bg-cyan-500/20"
        >
          0.4mm HD (0.28)
        </button>
        <button
          type="button"
          onClick={() => applyNozzlePreset(0.20)}
          className="rounded-lg border border-emerald-500/40 bg-emerald-500/10 px-2 py-1 font-semibold text-emerald-200 transition hover:bg-emerald-500/20"
          title="Maksimalus detalumas 0.4 mm antgaliui su Arachne sienelėmis (eksportas iki 500 px)"
        >
          0.4mm Ultra (0.20)
        </button>
      </div>

      {/* Physical dimensions & Resolution */}
      <div className="grid grid-cols-2 gap-3 text-xs">
        <label className="flex flex-col gap-1 text-slate-300">
          <span className="flex justify-between">
            <span>Plotis</span>
            <span className="font-mono text-cyan-300">{settings.widthMm} mm</span>
          </span>
          <input
            type="range"
            min={30}
            max={230}
            step={5}
            value={settings.widthMm}
            onChange={(e) => onChange({ widthMm: Number(e.target.value) })}
          />
        </label>

        <label className="flex flex-col gap-1 text-slate-300">
          <span className="flex justify-between">
            <span>Eksporto tinklas</span>
            <span className="font-mono text-cyan-300">{settings.gridResolution} px</span>
          </span>
          <input
            type="range"
            min={60}
            max={500}
            step={10}
            value={settings.gridResolution}
            onChange={(e) => onChange({ gridResolution: Number(e.target.value) })}
          />
        </label>
      </div>

      {/* Thickness & Layer Heights */}
      <div className="grid grid-cols-2 gap-3 text-xs">
        <label className="flex flex-col gap-1 text-slate-300">
          <span className="flex justify-between">
            <span>{isHueForge ? 'Min. pagrindas' : 'Pagrindo storis'}</span>
            <span className="font-mono text-cyan-300">{settings.baseThicknessMm.toFixed(2)} mm</span>
          </span>
          <input
            type="range"
            min={isHueForge ? 0.32 : 0}
            max={3.0}
            step={0.08}
            value={settings.baseThicknessMm}
            onChange={(e) => onChange({ baseThicknessMm: Number(e.target.value) })}
          />
        </label>

        <label className="flex flex-col gap-1 text-slate-300">
          <span className="flex justify-between">
            <span>{isHueForge ? 'Bendras aukštis' : 'Spalvų storis'}</span>
            <span className="font-mono text-cyan-300">{settings.colorThicknessMm.toFixed(2)} mm</span>
          </span>
          <input
            type="range"
            min={isHueForge ? 1.2 : 0.4}
            max={isHueForge ? 4.0 : 2.4}
            step={0.08}
            value={settings.colorThicknessMm}
            onChange={(e) => onChange({ colorThicknessMm: Number(e.target.value) })}
          />
        </label>
      </div>

      {/* Layer height selector */}
      <div className="grid grid-cols-2 gap-3 text-xs">
        <label className="flex flex-col gap-1 text-slate-300">
          <span>Sluoksnio aukštis (Layer)</span>
          <select
            value={settings.layerHeightMm}
            onChange={(e) => onChange({ layerHeightMm: Number(e.target.value) })}
            className="rounded-lg border border-slate-700 bg-slate-950 px-2 py-1.5 text-xs text-slate-100"
          >
            <option value={0.06}>0.06 mm (Ultra HQ 0.4mm)</option>
            <option value={0.08}>0.08 mm (HueForge HQ)</option>
            <option value={0.12}>0.12 mm (Smulkus)</option>
            <option value={0.16}>0.16 mm (Optimalus)</option>
            <option value={0.2}>0.20 mm (Standartas)</option>
          </select>
        </label>

        <label className="flex flex-col gap-1 text-slate-300">
          <span>Forma (Frame)</span>
          <select
            value={settings.shape}
            onChange={(e) => {
              const nextShape = e.target.value as ShapeFrame;
              if (nextShape === 'Bookmark') {
                onChange({
                  shape: 'Bookmark',
                  widthMm: 50,
                  baseThicknessMm: 0.4,
                  colorThicknessMm: isHueForge ? 1.28 : 0.48,
                  gridResolution: 420,
                  keychainHole: true,
                });
              } else if (isOrnamentShape(nextShape)) {
                onChange({
                  shape: nextShape,
                  widthMm: 85,
                  baseThicknessMm: isHueForge ? 0.56 : 0.8,
                  colorThicknessMm: isHueForge ? 1.92 : 0.6,
                  gridResolution: 340,
                  keychainHole: false,
                });
              } else {
                onChange({ shape: nextShape });
              }
            }}
            className="rounded-lg border border-slate-700 bg-slate-950 px-2 py-1.5 text-xs text-slate-100"
          >
            <optgroup label="Standartinės formos">
              <option value="RoundedRectangle">Suapvalintas stačiakampis</option>
              <option value="Bookmark">Knygų skirtukas (Bookmark 50×150)</option>
              <option value="Rectangle">Stačiakampis</option>
              <option value="Circle">Apskritimas (padėkliukas)</option>
              <option value="Silhouette">Siluetas (PNG be fono)</option>
            </optgroup>
            <optgroup label="Kalėdų eglutės žaisliukai">
              <option value="ChristmasOrnament">Burbulas (85 mm)</option>
              <option value="OrnamentStar">Žvaigždė (85 mm)</option>
              <option value="OrnamentTree">Eglutė (85 mm)</option>
              <option value="OrnamentHeart">Širdelė (85 mm)</option>
              <option value="OrnamentBell">Varpelis (85 mm)</option>
              <option value="OrnamentSnowflake">Snaigė / Medalionas (85 mm)</option>
            </optgroup>
          </select>
        </label>
      </div>

      {/* Quick 6-shape Christmas Ornament selector when any ornament shape is active */}
      {isOrnamentShape(settings.shape) && (
        <div className="space-y-1.5 rounded-lg border border-rose-500/30 bg-rose-950/20 p-2.5 text-[11px]">
          <div className="font-semibold text-rose-200">Kalėdų žaisliuko forma (su kilpute)</div>
          <div className="grid grid-cols-3 gap-1.5">
            {ORNAMENT_SHAPES.map((item) => (
              <button
                key={item.shape}
                type="button"
                onClick={() => onChange({ shape: item.shape, keychainHole: false })}
                className={`rounded-md border px-2 py-1 font-medium transition ${
                  settings.shape === item.shape
                    ? 'border-rose-400 bg-rose-500/30 text-white'
                    : 'border-slate-800 bg-slate-950 text-slate-300 hover:border-rose-500/50 hover:text-rose-100'
                }`}
              >
                {item.label}
              </button>
            ))}
          </div>
        </div>
      )}

      {/* Framing / Crop controls (Bookmark 1:3 & all Christmas Ornaments!) */}
      {(settings.shape === 'Bookmark' || isOrnamentShape(settings.shape) || settings.cropZoom > 1.01) && (
        <div className="space-y-2 rounded-lg border border-cyan-500/25 bg-cyan-950/15 p-2.5 text-[11px]">
          <div className="flex items-center justify-between text-cyan-200">
            <span className="font-semibold">
              {isOrnamentShape(settings.shape)
                ? 'Kadruotė / Pozicija (Eglutės žaisliukas)'
                : 'Kadruotė / Pozicija (1:3 skirtukas)'}
            </span>
            <button
              type="button"
              onClick={() => onChange({ cropZoom: 1.0, cropOffsetX: 0, cropOffsetY: 0 })}
              className="text-[10px] text-slate-400 hover:text-white"
            >
              Atstatyti
            </button>
          </div>
          <div className="grid grid-cols-3 gap-2 text-slate-300">
            <label className="flex flex-col gap-1">
              <span>Zoom ({settings.cropZoom.toFixed(1)}×)</span>
              <input
                type="range"
                min={1.0}
                max={2.6}
                step={0.1}
                value={settings.cropZoom}
                onChange={(e) => onChange({ cropZoom: Number(e.target.value) })}
              />
            </label>
            <label className="flex flex-col gap-1">
              <span>Kairė/Dešinė</span>
              <input
                type="range"
                min={-1.0}
                max={1.0}
                step={0.05}
                value={settings.cropOffsetX}
                onChange={(e) => onChange({ cropOffsetX: Number(e.target.value) })}
              />
            </label>
            <label className="flex flex-col gap-1">
              <span>Viršus/Apačia</span>
              <input
                type="range"
                min={-1.0}
                max={1.0}
                step={0.05}
                value={settings.cropOffsetY}
                onChange={(e) => onChange({ cropOffsetY: Number(e.target.value) })}
              />
            </label>
          </div>
        </div>
      )}

      {/* Mode-specific controls */}
      {isHueForge ? (
        <div className="space-y-2.5 border-t border-slate-800 pt-2.5 text-xs">
          <div className="grid grid-cols-2 gap-3">
            <label className="flex flex-col gap-1 text-slate-300">
              <span>Aukščio skaičiavimas</span>
              <select
                value={settings.hueForgeMapping}
                onChange={(e) => onChange({ hueForgeMapping: e.target.value as HueForgeMappingMode })}
                className="rounded-lg border border-slate-700 bg-slate-950 px-2 py-1.5 text-xs text-slate-100"
              >
                <option value="Luminance">Šviesumas (L* — tolygiausias)</option>
                <option value="ColorAware">Spalvų atitikimas (CIELAB)</option>
              </select>
            </label>

            <label className="flex flex-col justify-end gap-1.5 text-slate-300">
              <span className="flex items-center gap-2">
                <input
                  type="checkbox"
                  checked={settings.invertHeight}
                  onChange={(e) => onChange({ invertHeight: e.target.checked })}
                  className="rounded border-slate-700 bg-slate-900 accent-cyan-400"
                />
                <span>Invertuoti reljefą</span>
              </span>
              <span className="flex items-center gap-2">
                <input
                  type="checkbox"
                  checked={settings.hueForgeSingleMesh}
                  onChange={(e) => onChange({ hueForgeSingleMesh: e.target.checked })}
                  className="rounded border-slate-700 bg-slate-900 accent-cyan-400"
                />
                <span>1 vientisas mesh (rank. keit.)</span>
              </span>
            </label>
          </div>
        </div>
      ) : (
        <div className="space-y-2.5 border-t border-slate-800 pt-2.5 text-xs">
          <div className="grid grid-cols-2 gap-3">
            <label className="flex flex-col gap-1 text-slate-300">
              <span>Dithering (taškavimas)</span>
              <select
                value={settings.dithering}
                onChange={(e) => onChange({ dithering: e.target.value as DitheringMode })}
                className="rounded-lg border border-slate-700 bg-slate-950 px-2 py-1.5 text-xs text-slate-100"
              >
                <option value="None">Be taškavimo (švarūs plotai)</option>
                <option value="FloydSteinberg">Floyd-Steinberg (foto)</option>
                <option value="OrderedBayer">Bayer 4×4 (retro taškai)</option>
              </select>
            </label>

            <label className="flex flex-col gap-1 text-slate-300">
              <span>Pagrindo filamentas</span>
              <select
                value={settings.baseFilamentSlot}
                onChange={(e) => onChange({ baseFilamentSlot: Number(e.target.value) })}
                className="rounded-lg border border-slate-700 bg-slate-950 px-2 py-1.5 text-xs text-slate-100"
              >
                <option value={0}>Be atskiro pagrindo (kiauras)</option>
                {settings.filaments.filter((f) => f.enabled).map((f) => (
                  <option key={f.slotIndex} value={f.slotIndex}>
                    Slot {f.slotIndex} ({f.name} · {f.material})
                  </option>
                ))}
              </select>
            </label>
          </div>

          {settings.dithering === 'None' && (
            <label className="flex flex-col gap-1 text-slate-300">
              <span className="flex justify-between">
                <span>Smulkių pikselių valymas (Despeckle)</span>
                <span className="font-mono text-cyan-300">{settings.despecklePasses}×</span>
              </span>
              <input
                type="range"
                min={0}
                max={3}
                step={1}
                value={settings.despecklePasses}
                onChange={(e) => onChange({ despecklePasses: Number(e.target.value) })}
              />
            </label>
          )}
        </div>
      )}

      {/* Keychain hole & Image tone tweaks */}
      <div className="space-y-2 border-t border-slate-800 pt-2.5 text-xs">
        <div className="flex items-center justify-between">
          <label className="flex items-center gap-2 text-slate-300">
            <input
              type="checkbox"
              checked={settings.keychainHole}
              onChange={(e) => onChange({ keychainHole: e.target.checked })}
              className="rounded border-slate-700 bg-slate-900 accent-cyan-400"
            />
            <span>{settings.shape === 'Bookmark' ? 'Juostelės / kutuko skylutė viršuje' : 'Pakabuko skylutė viršuje'}</span>
          </label>
          {settings.keychainHole && (
            <span className="font-mono text-cyan-300">Ø {settings.keychainHoleDiameterMm.toFixed(1)} mm</span>
          )}
        </div>

        <div className="grid grid-cols-2 gap-2 pt-1">
          <label className="flex flex-col gap-1 text-[11px] text-slate-400">
            <span>Šviesumas ({settings.brightness.toFixed(2)})</span>
            <input
              type="range"
              min={-0.35}
              max={0.35}
              step={0.05}
              value={settings.brightness}
              onChange={(e) => onChange({ brightness: Number(e.target.value) })}
            />
          </label>
          <label className="flex flex-col gap-1 text-[11px] text-slate-400">
            <span>Kontrastas ({settings.contrast.toFixed(2)})</span>
            <input
              type="range"
              min={-0.35}
              max={0.45}
              step={0.05}
              value={settings.contrast}
              onChange={(e) => onChange({ contrast: Number(e.target.value) })}
            />
          </label>
          <label className="flex flex-col gap-1 text-[11px] text-slate-400">
            <span>Gamma ({settings.gamma.toFixed(2)})</span>
            <input
              type="range"
              min={0.5}
              max={2.0}
              step={0.05}
              value={settings.gamma}
              onChange={(e) => onChange({ gamma: Number(e.target.value) })}
            />
          </label>
          <label className="flex flex-col gap-1 text-[11px] text-slate-400">
            <span>Ryškumas ({settings.sharpness.toFixed(2)})</span>
            <input
              type="range"
              min={0}
              max={1.6}
              step={0.1}
              value={settings.sharpness}
              onChange={(e) => onChange({ sharpness: Number(e.target.value) })}
            />
          </label>
          <label className="flex flex-col gap-1 text-[11px] text-slate-400">
            <span>Mikro-detalės ({settings.localContrast.toFixed(2)})</span>
            <input
              type="range"
              min={0}
              max={1.0}
              step={0.05}
              value={settings.localContrast}
              onChange={(e) => onChange({ localContrast: Number(e.target.value) })}
            />
          </label>
          {isHueForge && (
            <label className="flex flex-col gap-1 text-[11px] text-slate-400">
              <span>Reljefo glotnin. ({settings.heightSmoothing.toFixed(2)})</span>
              <input
                type="range"
                min={0}
                max={1.0}
                step={0.05}
                value={settings.heightSmoothing}
                onChange={(e) => onChange({ heightSmoothing: Number(e.target.value) })}
              />
            </label>
          )}
        </div>
      </div>
    </div>
  );
}
