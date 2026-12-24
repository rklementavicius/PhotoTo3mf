import { useRef, useState } from 'react';
import { ImagePlus, Sparkles, Upload } from 'lucide-react';

interface UploadDropzoneProps {
  fileName: string | null;
  previewUrl: string | null;
  onFileSelected: (file: File) => void;
  onThreeMfSelected?: (file: File) => void;
  onOpenRemapper?: () => void;
  onInvalidFile?: (message: string) => void;
}

function createSamplePhotoFile(): Promise<File> {
  return new Promise((resolve, reject) => {
    const canvas = document.createElement('canvas');
    canvas.width = 512;
    canvas.height = 512;
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      reject(new Error('Canvas context unavailable'));
      return;
    }

    // Vibrant 4-tone sunset mountains landscape (looks great in BOTH Flat & HueForge!)
    const sky = ctx.createLinearGradient(0, 0, 0, 320);
    sky.addColorStop(0, '#0f172a');
    sky.addColorStop(0.45, '#be123c');
    sky.addColorStop(0.85, '#f59e0b');
    sky.addColorStop(1, '#fef3c7');
    ctx.fillStyle = sky;
    ctx.fillRect(0, 0, 512, 512);

    // Sun disc
    ctx.beginPath();
    ctx.arc(256, 200, 82, 0, Math.PI * 2);
    ctx.fillStyle = '#fffbeb';
    ctx.fill();

    // Distant mountain range
    ctx.beginPath();
    ctx.moveTo(0, 330);
    ctx.lineTo(95, 220);
    ctx.lineTo(185, 290);
    ctx.lineTo(295, 195);
    ctx.lineTo(410, 285);
    ctx.lineTo(512, 235);
    ctx.lineTo(512, 512);
    ctx.lineTo(0, 512);
    ctx.closePath();
    ctx.fillStyle = '#9f1239';
    ctx.fill();

    // Foreground dark silhouette ridge + pine silhouettes
    ctx.beginPath();
    ctx.moveTo(0, 385);
    ctx.lineTo(120, 315);
    ctx.lineTo(235, 365);
    ctx.lineTo(360, 295);
    ctx.lineTo(512, 370);
    ctx.lineTo(512, 512);
    ctx.lineTo(0, 512);
    ctx.closePath();
    ctx.fillStyle = '#111827';
    ctx.fill();

    // Lake reflection stripes
    ctx.fillStyle = '#f59e0b';
    for (let i = 0; i < 6; i++) {
      const w = 130 - i * 16;
      ctx.fillRect(256 - w / 2, 405 + i * 15, w, 6);
    }

    canvas.toBlob((blob) => {
      if (!blob) {
        reject(new Error('Failed to generate sample image'));
        return;
      }
      resolve(new File([blob], 'sunset_mountains_demo.png', { type: 'image/png' }));
    }, 'image/png');
  });
}

export function UploadDropzone({
  fileName,
  previewUrl,
  onFileSelected,
  onThreeMfSelected,
  onOpenRemapper,
  onInvalidFile,
}: UploadDropzoneProps) {
  const inputRef = useRef<HTMLInputElement | null>(null);
  const threeMfInputRef = useRef<HTMLInputElement | null>(null);
  const [dragging, setDragging] = useState(false);

  const handleFiles = (files: FileList | null) => {
    const file = files?.[0];
    if (!file) return;
    const ext = file.name.split('.').pop()?.toLowerCase() ?? '';
    if (ext === '3mf' && onThreeMfSelected) {
      onThreeMfSelected(file);
      return;
    }
    const allowedExt = new Set(['png', 'jpg', 'jpeg', 'webp', 'bmp', 'gif', 'jfif', 'avif', 'heic']);
    if (!file.type.startsWith('image/') && !allowedExt.has(ext)) {
      onInvalidFile?.(`Failas „${file.name}“ nėra palaikoma nuotrauka arba .3mf failas.`);
      return;
    }
    onFileSelected(file);
  };

  const handleSample = async () => {
    try {
      const sample = await createSamplePhotoFile();
      onFileSelected(sample);
    } catch {
      // ignore
    }
  };

  return (
    <div className="space-y-2">
      <div
        onDragOver={(e) => {
          e.preventDefault();
          setDragging(true);
        }}
        onDragLeave={() => setDragging(false)}
        onDrop={(e) => {
          e.preventDefault();
          setDragging(false);
          handleFiles(e.dataTransfer.files);
        }}
        onClick={() => inputRef.current?.click()}
        className={`group relative flex cursor-pointer items-center gap-3 rounded-xl border border-dashed p-3 transition ${
          dragging
            ? 'border-cyan-400 bg-cyan-500/15'
            : 'border-slate-700 bg-slate-900/70 hover:border-cyan-500/60 hover:bg-slate-900'
        }`}
      >
        <input
          ref={inputRef}
          type="file"
          accept="image/*,.png,.jpg,.jpeg,.webp,.bmp,.jfif,.3mf"
          className="hidden"
          onChange={(e) => {
            handleFiles(e.target.files);
            e.target.value = '';
          }}
        />
        <input
          ref={threeMfInputRef}
          type="file"
          accept=".3mf"
          className="hidden"
          onChange={(e) => {
            const f = e.target.files?.[0];
            if (f && onThreeMfSelected) onThreeMfSelected(f);
            e.target.value = '';
          }}
        />

        {previewUrl ? (
          <img
            src={previewUrl}
            alt="Įkelta nuotrauka"
            className="h-12 w-12 shrink-0 rounded-lg border border-slate-700 object-cover"
          />
        ) : (
          <div className="flex h-12 w-12 shrink-0 items-center justify-center rounded-lg bg-slate-800 text-cyan-400 group-hover:bg-cyan-500/15">
            <ImagePlus className="h-5 w-5" />
          </div>
        )}

        <div className="min-w-0 flex-1">
          <div className="truncate text-xs font-semibold text-slate-100">
            {fileName ?? 'Įkelk nuotrauką (PNG / JPG / WebP)'}
          </div>
          <div className="text-[11px] text-slate-400">
            {fileName ? 'Paspausk arba nutempk kitą nuotrauką' : 'Nutempk čia arba paspausk, kad pasirinktum'}
          </div>
        </div>

        <Upload className="h-4 w-4 shrink-0 text-slate-500 group-hover:text-cyan-400" />
      </div>

      <div className="grid grid-cols-1 gap-1.5 sm:grid-cols-2">
        {!fileName && (
          <button
            type="button"
            onClick={handleSample}
            className="flex items-center justify-center gap-1.5 rounded-lg border border-slate-800 bg-slate-900/50 px-2.5 py-1.5 text-xs text-slate-300 transition hover:border-cyan-500/40 hover:bg-slate-800/80 hover:text-cyan-200"
          >
            <Sparkles className="h-3.5 w-3.5 text-amber-400" />
            <span>Pavyzdinė foto</span>
          </button>
        )}

        <button
          type="button"
          onClick={() => {
            if (onThreeMfSelected) threeMfInputRef.current?.click();
            else onOpenRemapper?.();
          }}
          className={`flex items-center justify-center gap-1.5 rounded-lg border border-amber-500/40 bg-amber-500/10 px-2.5 py-1.5 text-xs font-medium text-amber-200 transition hover:bg-amber-500/20 ${
            fileName ? 'sm:col-span-2' : ''
          }`}
        >
          <Upload className="h-3.5 w-3.5 text-amber-400" />
          <span>Įkelti esamą .3mf (Keisti spalvas)</span>
        </button>
      </div>
    </div>
  );
}
