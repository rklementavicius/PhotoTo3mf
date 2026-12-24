import { Info, Layers } from 'lucide-react';
import type { ConversionMode, SwapInstruction } from '../types/conversion';

interface SwapSchedulePanelProps {
  mode: ConversionMode;
  layerHeightMm: number;
  schedule: SwapInstruction[];
  hueForgeSingleMesh: boolean;
}

export function SwapSchedulePanel({
  mode,
  layerHeightMm,
  schedule,
  hueForgeSingleMesh,
}: SwapSchedulePanelProps) {
  if (schedule.length === 0) return null;

  return (
    <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-3.5">
      <div className="mb-2.5 flex items-center justify-between">
        <div className="flex items-center gap-2">
          <Layers className="h-4 w-4 text-amber-400" />
          <h3 className="text-xs font-semibold tracking-wider text-slate-200 uppercase">
            {mode === 'HueForgeLayered' ? 'Spalvų keitimo grafikas (Z-Bands)' : 'Spalvų pasiskirstymas & ACE Pro Slotai'}
          </h3>
        </div>
        <span className="font-mono text-[11px] text-slate-400">Layer {layerHeightMm.toFixed(2)} mm</span>
      </div>

      <div className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
        {schedule.map((item) => (
          <div
            key={`${item.slotIndex}-${item.startLayer}`}
            className="flex items-center gap-2.5 rounded-lg border border-slate-800/90 bg-slate-950/75 px-3 py-2"
          >
            <span
              className="h-7 w-7 shrink-0 rounded-md border border-white/20 shadow-inner"
              style={{ backgroundColor: item.hexColor }}
            />
            <div className="min-w-0 flex-1">
              <div className="flex items-center justify-between gap-1 text-xs font-semibold text-slate-100">
                <span className="flex items-center gap-1.5 truncate">
                  <span>Slot {item.slotIndex}</span>
                  <span
                    className={`rounded px-1 py-0.5 text-[9px] font-bold ${
                      item.material?.startsWith('PETG')
                        ? 'bg-emerald-500/20 text-emerald-300'
                        : 'bg-cyan-500/15 text-cyan-300'
                    }`}
                  >
                    {item.material || 'PLA'}
                  </span>
                </span>
                <span className="font-mono text-[11px] text-cyan-300">{item.coveragePercent.toFixed(1)}%</span>
              </div>
              <div className="truncate text-[11px] text-slate-400">{item.filamentName}</div>
              <div className="font-mono text-[10px] text-amber-300/90">
                Sl. #{item.startLayer} · {item.startHeightMm.toFixed(2)}–{item.endHeightMm.toFixed(2)} mm
              </div>
            </div>
          </div>
        ))}
      </div>

      <div className="mt-2.5 flex items-start gap-2 rounded-lg border border-cyan-500/20 bg-cyan-950/20 px-3 py-2 text-[11px] text-slate-300">
        <Info className="mt-0.5 h-3.5 w-3.5 shrink-0 text-cyan-400" />
        <div>
          <strong className="text-cyan-200">0.4 mm antgalio HQ patarimas (Anycubic Slicer Next):</strong>{' '}
          {mode === 'HueForgeLayered' && !hueForgeSingleMesh ? (
            <>
              Įjunk <strong>Wall generator: Arachne</strong> (Min wall width ~70 %), <strong>Outer wall: 0.36–0.38 mm</strong>,{' '}
              <strong>1 wall loop</strong>, <strong>100 % rectilinear infill</strong> ir <strong>{layerHeightMm.toFixed(2)} mm</strong> sluoksnį —
              tai išspaudžia maksimalų detalumą iš 0.4 mm antgalio!
            </>
          ) : mode === 'HueForgeLayered' ? (
            <>
              Įjunk <strong>Arachne</strong>, <strong>Outer wall 0.36–0.38 mm</strong>, <strong>1 wall</strong>, <strong>100 % infill</strong> ir
              patikrink sluoksnių keitimus Preview lange.
            </>
          ) : (
            <>
              Įjunk <strong>Wall generator: Arachne</strong>, <strong>First layer line width: 0.36 mm</strong> ir <strong>1 wall on first layer</strong>.
              Plokščiam vaizdui apversk 180° veidu į PEI plokštelę!
            </>
          )}
        </div>
      </div>
    </div>
  );
}
