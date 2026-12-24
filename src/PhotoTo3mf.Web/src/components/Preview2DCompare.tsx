import { useState } from 'react';
import { Columns2 } from 'lucide-react';

interface Preview2DCompareProps {
  originalUrl: string | null;
  simulatedDataUrl: string | null;
  modeLabel: string;
}

export function Preview2DCompare({ originalUrl, simulatedDataUrl, modeLabel }: Preview2DCompareProps) {
  const [splitPercent, setSplitPercent] = useState(50);

  if (!originalUrl || !simulatedDataUrl) {
    return (
      <div className="flex h-full min-h-[420px] items-center justify-center rounded-xl border border-slate-800 bg-[#090d16] text-sm text-slate-500">
        Įkelk nuotrauką, kad pamatytum 2D palyginimą
      </div>
    );
  }

  return (
    <div className="flex h-full min-h-[420px] flex-col overflow-hidden rounded-xl border border-slate-800 bg-[#090d16]">
      <div className="flex items-center justify-between border-b border-slate-800/80 px-4 py-2.5 text-xs">
        <div className="flex items-center gap-2 font-medium text-slate-200">
          <Columns2 className="h-4 w-4 text-cyan-400" />
          <span>2D Palyginimas: Originalas vs {modeLabel}</span>
        </div>
        <div className="flex items-center gap-2 text-slate-400">
          <span>Originalas</span>
          <input
            type="range"
            min={0}
            max={100}
            value={splitPercent}
            onChange={(e) => setSplitPercent(Number(e.target.value))}
            className="w-28"
          />
          <span>Simuliacija</span>
        </div>
      </div>

      <div className="relative flex flex-1 items-center justify-center overflow-hidden p-6">
        <div
          className="relative max-h-[500px] max-w-full overflow-hidden rounded-lg border border-slate-800 shadow-2xl"
          style={{
            backgroundImage:
              'linear-gradient(45deg, #161e2e 25%, transparent 25%), linear-gradient(-45deg, #161e2e 25%, transparent 25%), linear-gradient(45deg, transparent 75%, #161e2e 75%), linear-gradient(-45deg, transparent 75%, #161e2e 75%)',
            backgroundSize: '16px 16px',
            backgroundPosition: '0 0, 0 8px, 8px -8px, -8px 0px',
          }}
        >
          {/* Simulated Print Preview (Bottom full layer) */}
          <img
            src={simulatedDataUrl}
            alt="3D spaudinio spalvų simuliacija"
            className="block max-h-[480px] max-w-full object-contain select-none"
          />

          {/* Original Photo Clipped to Left Side */}
          <img
            src={originalUrl}
            alt="Originali nuotrauka"
            className="pointer-events-none absolute inset-0 h-full w-full object-contain select-none"
            style={{ clipPath: `inset(0 ${100 - splitPercent}% 0 0)` }}
          />

          {/* Divider Line */}
          <div
            className="pointer-events-none absolute top-0 bottom-0 w-0.5 bg-cyan-400 shadow-[0_0_12px_rgba(34,211,238,0.9)]"
            style={{ left: `${splitPercent}%` }}
          />
        </div>
      </div>
    </div>
  );
}
