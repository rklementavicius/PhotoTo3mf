export type ConversionMode = 'FlatMultiColor' | 'ReliefMultiColor' | 'HueForgeLayered';
export type DitheringMode = 'None' | 'FloydSteinberg' | 'OrderedBayer';
export type ShapeFrame =
  | 'Rectangle'
  | 'RoundedRectangle'
  | 'Circle'
  | 'Silhouette'
  | 'Bookmark'
  | 'ChristmasOrnament'
  | 'OrnamentStar'
  | 'OrnamentTree'
  | 'OrnamentHeart'
  | 'OrnamentBell'
  | 'OrnamentSnowflake';

export const ORNAMENT_SHAPES: { shape: ShapeFrame; label: string }[] = [
  { shape: 'ChristmasOrnament', label: 'Burbulas' },
  { shape: 'OrnamentStar', label: 'Žvaigždė' },
  { shape: 'OrnamentTree', label: 'Eglutė' },
  { shape: 'OrnamentHeart', label: 'Širdelė' },
  { shape: 'OrnamentBell', label: 'Varpelis' },
  { shape: 'OrnamentSnowflake', label: 'Snaigė' },
];

export function isOrnamentShape(shape: ShapeFrame): boolean {
  return ORNAMENT_SHAPES.some((o) => o.shape === shape);
}
export type HueForgeMappingMode = 'Luminance' | 'ColorAware';
export type FilamentMaterial = 'PLA' | 'PLA Matte' | 'PLA Silk' | 'PETG';

export interface FilamentSlot {
  slotIndex: number;
  name: string;
  material: FilamentMaterial;
  hexColor: string;
  transmissionDistanceMm: number;
  swapHeightMm: number;
  reliefHeightMm: number;
  enabled: boolean;
}

export interface ConversionSettings {
  mode: ConversionMode;
  maxColors: number;
  widthMm: number;
  gridResolution: number;
  layerHeightMm: number;
  firstLayerHeightMm: number;
  baseThicknessMm: number;
  colorThicknessMm: number;
  baseFilamentSlot: number;
  shape: ShapeFrame;
  cornerRadiusPercent: number;
  keychainHole: boolean;
  keychainHoleDiameterMm: number;
  dithering: DitheringMode;
  hueForgeMapping: HueForgeMappingMode;
  hueForgeSingleMesh: boolean;
  despecklePasses: number;
  contrast: number;
  brightness: number;
  gamma: number;
  sharpness: number;
  localContrast: number;
  heightSmoothing: number;
  cropZoom: number;
  cropOffsetX: number;
  cropOffsetY: number;
  invertHeight: boolean;
  filaments: FilamentSlot[];
}

export interface SwapInstruction {
  slotIndex: number;
  filamentName: string;
  material: string;
  hexColor: string;
  startLayer: number;
  startHeightMm: number;
  endHeightMm: number;
  coveragePercent: number;
}

export interface PreviewMeshPartDto {
  slotIndex: number;
  name: string;
  material: string;
  hexColor: string;
  vertexCount: number;
  triangleCount: number;
  positionsBase64: string;
  indicesBase64: string;
  vertexColorsBase64?: string | null;
}

export interface ConversionPreviewResult {
  simulatedPreviewDataUrl: string;
  widthMm: number;
  heightMm: number;
  totalHeightMm: number;
  totalLayers: number;
  gridWidth: number;
  gridHeight: number;
  totalVertices: number;
  totalTriangles: number;
  allPartsWatertight: boolean;
  resolvedFilaments: FilamentSlot[];
  swapSchedule: SwapInstruction[];
  parts: PreviewMeshPartDto[];
}

export interface AnalyzeImageResult {
  originalWidth: number;
  originalHeight: number;
  suggestedFilaments: FilamentSlot[];
}

export interface FilamentCatalogItem {
  id: string;
  name: string;
  material: FilamentMaterial;
  hexColor: string;
  transmissionDistanceMm: number;
  group: string;
}

export interface FilamentPreset {
  id: string;
  name: string;
  category: string;
  material: string;
  description: string;
  filaments: FilamentSlot[];
}

export const DEFAULT_FILAMENTS: FilamentSlot[] = [
  {
    slotIndex: 1,
    name: 'Juoda',
    material: 'PLA',
    hexColor: '#141417',
    transmissionDistanceMm: 0.5,
    swapHeightMm: 0,
    reliefHeightMm: 0.4,
    enabled: true,
  },
  {
    slotIndex: 2,
    name: 'Balta',
    material: 'PLA',
    hexColor: '#F8FAFC',
    transmissionDistanceMm: 4.5,
    swapHeightMm: 0,
    reliefHeightMm: 0.8,
    enabled: true,
  },
  {
    slotIndex: 3,
    name: 'Pilka',
    material: 'PLA',
    hexColor: '#9CA3AF',
    transmissionDistanceMm: 3.0,
    swapHeightMm: 0,
    reliefHeightMm: 1.2,
    enabled: false,
  },
  {
    slotIndex: 4,
    name: 'Smėlio / Kūno',
    material: 'PLA Matte',
    hexColor: '#DFB48C',
    transmissionDistanceMm: 3.2,
    swapHeightMm: 0,
    reliefHeightMm: 1.6,
    enabled: false,
  },
];

export const DEFAULT_SETTINGS: ConversionSettings = {
  mode: 'HueForgeLayered',
  maxColors: 2,
  widthMm: 120,
  gridResolution: 340,
  layerHeightMm: 0.08,
  firstLayerHeightMm: 0.16,
  baseThicknessMm: 0.48,
  colorThicknessMm: 2.24,
  baseFilamentSlot: 1,
  shape: 'RoundedRectangle',
  cornerRadiusPercent: 5,
  keychainHole: false,
  keychainHoleDiameterMm: 4.5,
  dithering: 'None',
  hueForgeMapping: 'Luminance',
  hueForgeSingleMesh: false,
  despecklePasses: 1,
  contrast: 0.05,
  brightness: 0,
  gamma: 1.0,
  sharpness: 0.45,
  localContrast: 0.3,
  heightSmoothing: 0.2,
  cropZoom: 1.0,
  cropOffsetX: 0,
  cropOffsetY: 0,
  invertHeight: false,
  filaments: DEFAULT_FILAMENTS,
};
