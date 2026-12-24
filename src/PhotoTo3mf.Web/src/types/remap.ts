import type { FilamentMaterial, PreviewMeshPartDto } from './conversion';

export interface ThreeMfSlotInfo {
  sourceSlot: number;
  name: string;
  hexColor: string;
  material: string;
  usageSummary: string;
}

export interface ThreeMfPartInfo {
  objectId: string;
  partId: string;
  name: string;
  extruder: number;
  triangleCount: number;
}

export interface ThreeMfLayerSwapInfo {
  topZMm: number;
  extruder: number;
  hexColor: string;
}

export interface ThreeMfInspectResult {
  fileName: string;
  detectedFormat: string;
  hasProjectSettings: boolean;
  hasLayerSwaps: boolean;
  hasPaintColors: boolean;
  widthMm: number;
  heightMm: number;
  depthMm: number;
  totalTriangles: number;
  thumbnailDataUrl: string | null;
  slots: ThreeMfSlotInfo[];
  parts: ThreeMfPartInfo[];
  layerSwaps: ThreeMfLayerSwapInfo[];
  previewParts: PreviewMeshPartDto[];
}

export interface ThreeMfRemapSlotMapping {
  sourceSlot: number;
  targetSlot: number;
  targetHexColor: string;
  targetMaterial: FilamentMaterial;
  targetName: string;
}

export interface ThreeMfRemapRequest {
  slotMappings: ThreeMfRemapSlotMapping[];
  layerSwaps?: ThreeMfLayerSwapInfo[];
  paintZLayersOntoMesh: boolean;
  stripPrinterProfile: boolean;
}
