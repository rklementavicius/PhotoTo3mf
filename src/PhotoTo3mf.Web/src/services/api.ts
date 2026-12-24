import type {
  AnalyzeImageResult,
  ConversionPreviewResult,
  ConversionSettings,
  FilamentCatalogItem,
  FilamentPreset,
} from '../types/conversion';
import type { ThreeMfInspectResult, ThreeMfRemapRequest } from '../types/remap';

async function parseError(res: Response): Promise<string> {
  try {
    const data = (await res.json()) as { error?: string };
    if (data?.error) return data.error;
  } catch {
    // ignore JSON parse failure
  }
  return `Serverio klaida (${res.status})`;
}

export async function fetchFilamentPresets(): Promise<FilamentPreset[]> {
  const res = await fetch('/api/presets/filaments');
  if (!res.ok) throw new Error(await parseError(res));
  return (await res.json()) as FilamentPreset[];
}

export async function fetchFilamentCatalog(): Promise<FilamentCatalogItem[]> {
  const res = await fetch('/api/presets/catalog');
  if (!res.ok) throw new Error(await parseError(res));
  return (await res.json()) as FilamentCatalogItem[];
}

export async function analyzeImagePalette(file: File, maxColors: number): Promise<AnalyzeImageResult> {
  const form = new FormData();
  form.append('file', file);
  form.append('maxColors', String(maxColors));

  const res = await fetch('/api/convert/analyze', {
    method: 'POST',
    body: form,
  });

  if (!res.ok) throw new Error(await parseError(res));
  return (await res.json()) as AnalyzeImageResult;
}

export async function generatePreview(
  file: File,
  settings: ConversionSettings,
  signal?: AbortSignal,
): Promise<ConversionPreviewResult> {
  const form = new FormData();
  form.append('file', file);
  form.append('settingsJson', JSON.stringify(settings));

  const res = await fetch('/api/convert/preview', {
    method: 'POST',
    body: form,
    signal,
  });

  if (!res.ok) throw new Error(await parseError(res));
  return (await res.json()) as ConversionPreviewResult;
}

export async function downloadThreeMf(file: File, settings: ConversionSettings): Promise<string> {
  const form = new FormData();
  form.append('file', file);
  form.append('settingsJson', JSON.stringify(settings));

  const res = await fetch('/api/convert/export-3mf', {
    method: 'POST',
    body: form,
  });

  if (!res.ok) throw new Error(await parseError(res));

  const blob = await res.blob();
  const disposition = res.headers.get('Content-Disposition');
  let filename = `PhotoTo3mf_${settings.mode}.3mf`;
  if (disposition) {
    const match = /filename\*?=(?:UTF-8''|")?([^";\n]+)/i.exec(disposition);
    if (match?.[1]) {
      filename = decodeURIComponent(match[1].replace(/"/g, ''));
    }
  }

  const url = URL.createObjectURL(blob);
  try {
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
  } finally {
    URL.revokeObjectURL(url);
  }

  return filename;
}

export async function inspectThreeMf(file: File): Promise<ThreeMfInspectResult> {
  const form = new FormData();
  form.append('file', file);

  const res = await fetch('/api/remap/inspect', {
    method: 'POST',
    body: form,
  });

  if (!res.ok) throw new Error(await parseError(res));
  return (await res.json()) as ThreeMfInspectResult;
}

export async function downloadRemappedThreeMf(
  file: File,
  request: ThreeMfRemapRequest,
): Promise<string> {
  const form = new FormData();
  form.append('file', file);
  form.append('requestJson', JSON.stringify(request));

  const res = await fetch('/api/remap/apply', {
    method: 'POST',
    body: form,
  });

  if (!res.ok) throw new Error(await parseError(res));

  const blob = await res.blob();
  const disposition = res.headers.get('Content-Disposition');
  let filename = `${file.name.replace(/\.3mf$/i, '')}_remapped.3mf`;
  if (disposition) {
    const match = /filename\*?=(?:UTF-8''|")?([^";\n]+)/i.exec(disposition);
    if (match?.[1]) {
      filename = decodeURIComponent(match[1].replace(/"/g, ''));
    }
  }

  const url = URL.createObjectURL(blob);
  try {
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
  } finally {
    URL.revokeObjectURL(url);
  }

  return filename;
}
