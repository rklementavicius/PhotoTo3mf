import { useEffect, useRef, useState } from 'react';
import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { Box, Eye, EyeOff, Grid3X3, RotateCcw } from 'lucide-react';
import type { ConversionPreviewResult } from '../types/conversion';

interface Viewport3DProps {
  preview: ConversionPreviewResult | null;
  loading: boolean;
}

function decodeBase64ToFloat32(b64: string): Float32Array {
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) {
    bytes[i] = bin.charCodeAt(i);
  }
  return new Float32Array(bytes.buffer);
}

function decodeBase64ToUint32(b64: string): Uint32Array {
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) {
    bytes[i] = bin.charCodeAt(i);
  }
  return new Uint32Array(bytes.buffer);
}

function decodeBase64ToNormalizedRgb(b64: string): Float32Array {
  const bin = atob(b64);
  const floats = new Float32Array(bin.length);
  for (let i = 0; i < bin.length; i++) {
    // Convert sRGB [0..255] to linear RGB so Three.js ACESFilmic tone mapping matches 2D preview accurately
    const s = bin.charCodeAt(i) / 255;
    floats[i] = s <= 0.04045 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  }
  return floats;
}

export function Viewport3D({ preview, loading }: Viewport3DProps) {
  const mountRef = useRef<HTMLDivElement | null>(null);
  const sceneRef = useRef<THREE.Scene | null>(null);
  const cameraRef = useRef<THREE.PerspectiveCamera | null>(null);
  const controlsRef = useRef<OrbitControls | null>(null);
  const modelGroupRef = useRef<THREE.Group | null>(null);
  const meshesBySlotRef = useRef<Map<number, THREE.Mesh[]>>(new Map());
  const lastSpanRef = useRef<number>(0);

  const [wireframe, setWireframe] = useState(false);
  const [opticalShading, setOpticalShading] = useState(true);
  const [hiddenSlots, setHiddenSlots] = useState<Set<number>>(new Set());

  const hasOpticalColors = Boolean(preview?.parts.some((p) => Boolean(p.vertexColorsBase64)));

  // Initialize Three.js scene once
  useEffect(() => {
    const container = mountRef.current;
    if (!container) return;

    const scene = new THREE.Scene();
    scene.background = new THREE.Color('#090d16');
    sceneRef.current = scene;

    const width = container.clientWidth || 800;
    const height = container.clientHeight || 520;

    const camera = new THREE.PerspectiveCamera(42, width / height, 0.5, 2000);
    camera.position.set(110, 125, 130);
    cameraRef.current = camera;

    const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    renderer.setSize(width, height);
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.08;
    container.appendChild(renderer.domElement);

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;
    controls.dampingFactor = 0.08;
    controls.maxPolarAngle = Math.PI * 0.49;
    controls.minDistance = 20;
    controls.maxDistance = 600;
    controls.target.set(0, 1, 0);
    controlsRef.current = controls;

    // Studio Lighting
    const hemi = new THREE.HemisphereLight('#f8fafc', '#1e293b', 0.95);
    scene.add(hemi);

    const keyLight = new THREE.DirectionalLight('#ffffff', 1.35);
    keyLight.position.set(140, 220, 160);
    keyLight.castShadow = true;
    keyLight.shadow.mapSize.set(1024, 1024);
    scene.add(keyLight);

    const fillLight = new THREE.DirectionalLight('#7dd3fc', 0.45);
    fillLight.position.set(-150, 90, -120);
    scene.add(fillLight);

    // 250x250 mm Anycubic Kobra 3 Build Plate
    const plateGeo = new THREE.PlaneGeometry(250, 250);
    const plateMat = new THREE.MeshStandardMaterial({
      color: '#111827',
      roughness: 0.82,
      metalness: 0.12,
    });
    const plate = new THREE.Mesh(plateGeo, plateMat);
    plate.rotation.x = -Math.PI / 2;
    plate.position.y = -0.08;
    plate.receiveShadow = true;
    scene.add(plate);

    const grid = new THREE.GridHelper(250, 25, '#334155', '#1e293b');
    grid.position.y = -0.02;
    scene.add(grid);

    // Subtle build-plate border frame
    const borderGeo = new THREE.EdgesGeometry(new THREE.BoxGeometry(250, 0.2, 250));
    const borderMat = new THREE.LineBasicMaterial({ color: '#0ea5e9', transparent: true, opacity: 0.35 });
    const border = new THREE.LineSegments(borderGeo, borderMat);
    border.position.y = -0.1;
    scene.add(border);

    // Container group for Z-up 3MF model rotated into Three.js Y-up space
    const modelGroup = new THREE.Group();
    modelGroup.rotation.x = -Math.PI / 2;
    scene.add(modelGroup);
    modelGroupRef.current = modelGroup;

    let rafId = 0;
    const onContextLost = (e: Event) => {
      e.preventDefault();
    };
    renderer.domElement.addEventListener('webglcontextlost', onContextLost, false);

    const animate = () => {
      rafId = requestAnimationFrame(animate);
      if (renderer.getContext().isContextLost()) return;
      controls.update();
      renderer.render(scene, camera);
    };
    animate();

    const resizeObserver = new ResizeObserver((entries) => {
      const rect = entries[0]?.contentRect;
      if (!rect || rect.width <= 0 || rect.height <= 0) return;
      camera.aspect = rect.width / rect.height;
      camera.updateProjectionMatrix();
      renderer.setSize(rect.width, rect.height);
    });
    resizeObserver.observe(container);

    return () => {
      cancelAnimationFrame(rafId);
      renderer.domElement.removeEventListener('webglcontextlost', onContextLost);
      resizeObserver.disconnect();
      controls.dispose();

      // Dispose static plate resources
      plateGeo.dispose();
      plateMat.dispose();
      borderGeo.dispose();
      borderMat.dispose();
      grid.dispose();

      // Dispose dynamic model resources
      disposeModelGroup(modelGroup);

      renderer.dispose();
      if (renderer.domElement.parentNode === container) {
        container.removeChild(renderer.domElement);
      }
    };
  }, []);

  // Rebuild meshes when preview changes
  useEffect(() => {
    const group = modelGroupRef.current;
    if (!group) return;

    disposeModelGroup(group);
    meshesBySlotRef.current.clear();

    if (!preview || preview.parts.length === 0) return;

    const offsetX = -preview.widthMm / 2;
    const offsetY = -preview.heightMm / 2;

    for (const part of preview.parts) {
      const positions = decodeBase64ToFloat32(part.positionsBase64);
      const indices = decodeBase64ToUint32(part.indicesBase64);

      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
      geo.setIndex(new THREE.BufferAttribute(indices, 1));
      geo.translate(offsetX, offsetY, 0);
      geo.computeVertexNormals();

      const useVertexColors = opticalShading && Boolean(part.vertexColorsBase64);
      if (useVertexColors && part.vertexColorsBase64) {
        const colors = decodeBase64ToNormalizedRgb(part.vertexColorsBase64);
        geo.setAttribute('color', new THREE.BufferAttribute(colors, 3));
      }

      const matProps = getMaterialFinish(part.material);
      const mat = new THREE.MeshStandardMaterial({
        color: useVertexColors ? new THREE.Color('#ffffff') : new THREE.Color(part.hexColor),
        vertexColors: useVertexColors,
        roughness: matProps.roughness,
        metalness: matProps.metalness,
        wireframe,
      });

      const mesh = new THREE.Mesh(geo, mat);
      mesh.castShadow = true;
      mesh.receiveShadow = true;
      mesh.visible = !hiddenSlots.has(part.slotIndex);
      group.add(mesh);

      const list = meshesBySlotRef.current.get(part.slotIndex) ?? [];
      list.push(mesh);
      meshesBySlotRef.current.set(part.slotIndex, list);
    }

    // Auto-frame camera smoothly when model dimensions change notably
    const span = Math.max(preview.widthMm, preview.heightMm);
    if (Math.abs(span - lastSpanRef.current) > 15 && cameraRef.current && controlsRef.current) {
      lastSpanRef.current = span;
      const dist = Math.max(60, span * 1.45);
      cameraRef.current.position.set(dist * 0.55, dist * 0.85, dist * 0.65);
      controlsRef.current.target.set(0, preview.totalHeightMm * 0.5, 0);
      controlsRef.current.update();
    }
  }, [preview, opticalShading]);

  // Sync wireframe toggle without rebuilding geometry
  useEffect(() => {
    const group = modelGroupRef.current;
    if (!group) return;
    group.traverse((obj) => {
      if (obj instanceof THREE.Mesh && obj.material instanceof THREE.MeshStandardMaterial) {
        obj.material.wireframe = wireframe;
      }
    });
  }, [wireframe]);

  // Sync slot visibility toggles
  useEffect(() => {
    for (const [slot, meshes] of meshesBySlotRef.current.entries()) {
      const visible = !hiddenSlots.has(slot);
      for (const m of meshes) {
        m.visible = visible;
      }
    }
  }, [hiddenSlots]);

  const setCameraPreset = (preset: 'iso' | 'top' | 'front') => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;
    const span = Math.max(preview?.widthMm ?? 100, preview?.heightMm ?? 100);
    const dist = Math.max(85, span * 1.35);

    if (preset === 'top') {
      cam.position.set(0, dist * 1.15, 0.01);
    } else if (preset === 'front') {
      cam.position.set(0, dist * 0.25, dist * 0.95);
    } else {
      cam.position.set(dist * 0.65, dist * 0.78, dist * 0.75);
    }
    ctrl.target.set(0, (preview?.totalHeightMm ?? 2) * 0.5, 0);
    ctrl.update();
  };

  const toggleSlot = (slotIndex: number) => {
    setHiddenSlots((prev) => {
      const next = new Set(prev);
      if (next.has(slotIndex)) next.delete(slotIndex);
      else next.add(slotIndex);
      return next;
    });
  };

  return (
    <div className="relative flex h-full w-full flex-col overflow-hidden rounded-xl border border-slate-800 bg-[#090d16]">
      {/* Top Floating Toolbar */}
      <div className="pointer-events-none absolute top-3 right-3 left-3 z-10 flex flex-wrap items-center justify-between gap-2">
        <div className="pointer-events-auto flex items-center gap-1.5 rounded-lg border border-slate-800 bg-slate-950/85 px-2.5 py-1.5 text-xs backdrop-blur-md">
          <Box className="h-3.5 w-3.5 text-cyan-400" />
          <span className="font-medium text-slate-200">3D Peržiūra</span>
          <span className="text-slate-500">·</span>
          <span className="text-slate-400">250×250 mm padas</span>
          {preview && (
            <>
              <span className="text-slate-500">·</span>
              <span className="text-cyan-300">
                {preview.widthMm.toFixed(0)}×{preview.heightMm.toFixed(0)}×{preview.totalHeightMm.toFixed(2)} mm
              </span>
              <span className="text-slate-500">·</span>
              <span className={preview.allPartsWatertight ? 'text-emerald-400' : 'text-amber-400'}>
                {preview.allPartsWatertight ? 'Watertight ✓' : 'Check Mesh'}
              </span>
            </>
          )}
        </div>

        <div className="pointer-events-auto flex items-center gap-1 rounded-lg border border-slate-800 bg-slate-950/85 p-1 backdrop-blur-md">
          {hasOpticalColors && (
            <button
              type="button"
              onClick={() => setOpticalShading((v) => !v)}
              className={`rounded px-2 py-1 text-xs font-medium transition ${
                opticalShading ? 'bg-amber-500/20 text-amber-300' : 'text-slate-300 hover:bg-slate-800'
              }`}
              title="Perjungti tarp optinės spalvų simuliacijos ir grynų 4 filamentų sluoksnių"
            >
              {opticalShading ? 'Optinis' : 'Slotai'}
            </button>
          )}
          <button
            type="button"
            onClick={() => setCameraPreset('iso')}
            className="rounded px-2 py-1 text-xs text-slate-300 hover:bg-slate-800 hover:text-white"
            title="Izometrinis vaizdas"
          >
            ISO
          </button>
          <button
            type="button"
            onClick={() => setCameraPreset('top')}
            className="rounded px-2 py-1 text-xs text-slate-300 hover:bg-slate-800 hover:text-white"
            title="Vaizdas iš viršaus"
          >
            Viršus
          </button>
          <button
            type="button"
            onClick={() => setCameraPreset('front')}
            className="rounded px-2 py-1 text-xs text-slate-300 hover:bg-slate-800 hover:text-white"
            title="Šoninis reljefo vaizdas"
          >
            Reljefas
          </button>
          <button
            type="button"
            onClick={() => setWireframe((w) => !w)}
            className={`flex items-center gap-1 rounded px-2 py-1 text-xs transition ${
              wireframe ? 'bg-cyan-500/20 text-cyan-300' : 'text-slate-300 hover:bg-slate-800'
            }`}
            title="Tinklelis (Wireframe)"
          >
            <Grid3X3 className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            onClick={() => setCameraPreset('iso')}
            className="rounded px-1.5 py-1 text-xs text-slate-400 hover:bg-slate-800 hover:text-white"
            title="Atstatyti kamerą"
          >
            <RotateCcw className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Three.js Canvas Mount */}
      <div ref={mountRef} className="h-full min-h-[420px] w-full flex-1 cursor-grab active:cursor-grabbing" />

      {/* Bottom Filament Visibility Pills */}
      {preview && preview.resolvedFilaments.length > 0 && (
        <div className="pointer-events-none absolute right-3 bottom-3 left-3 z-10 flex flex-wrap items-center justify-between gap-2">
          <div className="pointer-events-auto flex flex-wrap items-center gap-1.5">
            {preview.resolvedFilaments.map((f) => {
              const isHidden = hiddenSlots.has(f.slotIndex);
              return (
                <button
                  key={f.slotIndex}
                  type="button"
                  onClick={() => toggleSlot(f.slotIndex)}
                  className={`flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs font-medium backdrop-blur-md transition ${
                    isHidden
                      ? 'border-slate-700 bg-slate-900/70 text-slate-500 line-through'
                      : 'border-slate-700/80 bg-slate-950/85 text-slate-200 hover:border-cyan-500/60'
                  }`}
                >
                  <span
                    className="h-2.5 w-2.5 rounded-full border border-white/25"
                    style={{ backgroundColor: f.hexColor }}
                  />
                  <span>Slot {f.slotIndex}</span>
                  {isHidden ? <EyeOff className="h-3 w-3" /> : <Eye className="h-3 w-3 text-slate-400" />}
                </button>
              );
            })}
          </div>

          <div className="pointer-events-auto rounded-lg border border-slate-800 bg-slate-950/80 px-2.5 py-1 text-[11px] text-slate-400 backdrop-blur-md">
            {preview.totalTriangles.toLocaleString()} trikampių · {preview.parts.length} dal. · {preview.totalLayers} sl.
          </div>
        </div>
      )}

      {/* Loading Overlay */}
      {loading && (
        <div className="absolute inset-0 z-20 flex items-center justify-center bg-slate-950/55 backdrop-blur-[2px]">
          <div className="flex items-center gap-3 rounded-xl border border-cyan-500/30 bg-slate-900/95 px-4 py-3 text-sm text-cyan-200 shadow-2xl">
            <div className="h-4 w-4 animate-spin rounded-full border-2 border-cyan-400 border-t-transparent" />
            <span>Generuojamas 3D tinklas...</span>
          </div>
        </div>
      )}
    </div>
  );
}

function getMaterialFinish(material?: string): { roughness: number; metalness: number } {
  switch (material) {
    case 'PETG':
      return { roughness: 0.24, metalness: 0.06 };
    case 'PLA Matte':
      return { roughness: 0.72, metalness: 0.01 };
    case 'PLA Silk':
      return { roughness: 0.2, metalness: 0.34 };
    default:
      return { roughness: 0.44, metalness: 0.03 };
  }
}

function disposeModelGroup(group: THREE.Group) {
  while (group.children.length > 0) {
    const child = group.children[0];
    group.remove(child);
    if (child instanceof THREE.Mesh) {
      child.geometry.dispose();
      if (Array.isArray(child.material)) {
        child.material.forEach((m) => m.dispose());
      } else {
        child.material.dispose();
      }
    }
  }
}
