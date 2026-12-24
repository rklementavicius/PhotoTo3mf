using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Geometry;

/// <summary>
/// Builds strictly 2-manifold, watertight, outward-oriented triangle meshes from 2D grid masks
/// with either flat uniform tops or smooth heightfield tops. Automatically resolves checkerboard
/// pinch vertices so every edge has exactly 2 incident triangles (0 boundary / 0 non-manifold edges).
/// </summary>
public static class WatertightGridMeshBuilder
{
    public static TriangleMesh BuildLayerMesh(
        int gridW,
        int gridH,
        float pixelSizeMm,
        bool[] activeMask,
        float zBottom,
        Func<int, int, float> getCellTopZ,
        int slotIndex,
        string name,
        string hexColor,
        Func<int, int, RgbColor>? getCellOpticalColor = null,
        string material = "PLA")
    {
        var mesh = new TriangleMesh
        {
            SlotIndex = slotIndex,
            Name = name,
            Material = material,
            HexColor = hexColor
        };
        RgbColor fallbackColor = RgbColor.FromHex(hexColor);

        // Check if any cell is active
        bool anyActive = false;
        for (int i = 0; i < activeMask.Length; i++)
        {
            if (activeMask[i])
            {
                anyActive = true;
                break;
            }
        }
        if (!anyActive)
            return mesh;

        bool IsActive(int gx, int gy) =>
            gx >= 0 && gx < gridW && gy >= 0 && gy < gridH && activeMask[gy * gridW + gx];

        int vertCols = gridW + 1;
        int vertRows = gridH + 1;

        // Precompute top height per grid corner (using max of incident active cells, always > zBottom)
        const float minWallThickness = 0.04f;
        var cornerTopZ = new float[vertCols * vertRows];
        var isPinchCorner = new bool[vertCols * vertRows];

        // Vertex tables:
        // Regular (non-pinch) corners: index stored in botVert[cIdx], topVert[cIdx].
        // Pinch corners (diagonal checkerboard): two separate pairs — slot A (TL/TR) and slot B (BR/BL)
        // slightly inset toward their respective cells so the two diagonal components stay strictly 2-manifold.
        var botVertA = new int[vertCols * vertRows];
        var topVertA = new int[vertCols * vertRows];
        var botVertB = new int[vertCols * vertRows];
        var topVertB = new int[vertCols * vertRows];
        Array.Fill(botVertA, -1);
        Array.Fill(topVertA, -1);
        Array.Fill(botVertB, -1);
        Array.Fill(topVertB, -1);

        // World coordinates:
        // Cell (gx, gy) spans world X: [gx*s, (gx+1)*s], world Y: [(gridH-1-gy)*s, (gridH-gy)*s].
        // So grid vertex (vx, vy) in image-corner space has:
        //   worldX = vx * pixelSizeMm
        //   worldY = (gridH - vy) * pixelSizeMm
        // Incident cells around corner (vx, vy):
        //   TL = (vx - 1, vy - 1)   [world NW: x0..vx, vy..y1]
        //   TR = (vx,     vy - 1)   [world NE]
        //   BL = (vx - 1, vy    )   [world SW]
        //   BR = (vx,     vy    )   [world SE]
        float pinchOffset = MathF.Min(0.002f, pixelSizeMm * 0.01f);

        for (int vy = 0; vy < vertRows; vy++)
        {
            float wy = (gridH - vy) * pixelSizeMm;
            for (int vx = 0; vx < vertCols; vx++)
            {
                bool tl = IsActive(vx - 1, vy - 1);
                bool tr = IsActive(vx, vy - 1);
                bool bl = IsActive(vx - 1, vy);
                bool br = IsActive(vx, vy);

                if (!tl && !tr && !bl && !br)
                    continue;

                float wx = vx * pixelSizeMm;
                int cIdx = vy * vertCols + vx;

                bool diagMain = tl && br && !tr && !bl; // TL + BR pinch
                bool diagAnti = tr && bl && !tl && !br; // TR + BL pinch

                if (diagMain)
                {
                    isPinchCorner[cIdx] = true;
                    float zTl = MathF.Max(zBottom + minWallThickness, getCellTopZ(vx - 1, vy - 1));
                    float zBr = MathF.Max(zBottom + minWallThickness, getCellTopZ(vx, vy));
                    RgbColor cTl = getCellOpticalColor is not null ? getCellOpticalColor(vx - 1, vy - 1) : fallbackColor;
                    RgbColor cBr = getCellOpticalColor is not null ? getCellOpticalColor(vx, vy) : fallbackColor;

                    // A = TL (inset -X, +Y in world space)
                    botVertA[cIdx] = AddVertex(mesh, wx - pinchOffset, wy + pinchOffset, zBottom, getCellOpticalColor is not null ? cTl : null);
                    topVertA[cIdx] = AddVertex(mesh, wx - pinchOffset, wy + pinchOffset, zTl, getCellOpticalColor is not null ? cTl : null);

                    // B = BR (inset +X, -Y in world space)
                    botVertB[cIdx] = AddVertex(mesh, wx + pinchOffset, wy - pinchOffset, zBottom, getCellOpticalColor is not null ? cBr : null);
                    topVertB[cIdx] = AddVertex(mesh, wx + pinchOffset, wy - pinchOffset, zBr, getCellOpticalColor is not null ? cBr : null);
                }
                else if (diagAnti)
                {
                    isPinchCorner[cIdx] = true;
                    float zTr = MathF.Max(zBottom + minWallThickness, getCellTopZ(vx, vy - 1));
                    float zBl = MathF.Max(zBottom + minWallThickness, getCellTopZ(vx - 1, vy));
                    RgbColor cTr = getCellOpticalColor is not null ? getCellOpticalColor(vx, vy - 1) : fallbackColor;
                    RgbColor cBl = getCellOpticalColor is not null ? getCellOpticalColor(vx - 1, vy) : fallbackColor;

                    // A = TR (inset +X, +Y in world space)
                    botVertA[cIdx] = AddVertex(mesh, wx + pinchOffset, wy + pinchOffset, zBottom, getCellOpticalColor is not null ? cTr : null);
                    topVertA[cIdx] = AddVertex(mesh, wx + pinchOffset, wy + pinchOffset, zTr, getCellOpticalColor is not null ? cTr : null);

                    // B = BL (inset -X, -Y in world space)
                    botVertB[cIdx] = AddVertex(mesh, wx - pinchOffset, wy - pinchOffset, zBottom, getCellOpticalColor is not null ? cBl : null);
                    topVertB[cIdx] = AddVertex(mesh, wx - pinchOffset, wy - pinchOffset, zBl, getCellOpticalColor is not null ? cBl : null);
                }
                else
                {
                    // Average active incident cell heights for smooth relief (for flat layers all equal!)
                    float sumZ = 0f;
                    int sumR = 0, sumG = 0, sumB = 0;
                    int cnt = 0;
                    if (tl)
                    {
                        sumZ += getCellTopZ(vx - 1, vy - 1);
                        if (getCellOpticalColor is not null) { var cc = getCellOpticalColor(vx - 1, vy - 1); sumR += cc.R; sumG += cc.G; sumB += cc.B; }
                        cnt++;
                    }
                    if (tr)
                    {
                        sumZ += getCellTopZ(vx, vy - 1);
                        if (getCellOpticalColor is not null) { var cc = getCellOpticalColor(vx, vy - 1); sumR += cc.R; sumG += cc.G; sumB += cc.B; }
                        cnt++;
                    }
                    if (bl)
                    {
                        sumZ += getCellTopZ(vx - 1, vy);
                        if (getCellOpticalColor is not null) { var cc = getCellOpticalColor(vx - 1, vy); sumR += cc.R; sumG += cc.G; sumB += cc.B; }
                        cnt++;
                    }
                    if (br)
                    {
                        sumZ += getCellTopZ(vx, vy);
                        if (getCellOpticalColor is not null) { var cc = getCellOpticalColor(vx, vy); sumR += cc.R; sumG += cc.G; sumB += cc.B; }
                        cnt++;
                    }

                    float zTop = MathF.Max(zBottom + minWallThickness, sumZ / cnt);
                    cornerTopZ[cIdx] = zTop;
                    RgbColor? avgCol = getCellOpticalColor is not null
                        ? new RgbColor((byte)(sumR / cnt), (byte)(sumG / cnt), (byte)(sumB / cnt))
                        : null;

                    botVertA[cIdx] = AddVertex(mesh, wx, wy, zBottom, avgCol);
                    topVertA[cIdx] = AddVertex(mesh, wx, wy, zTop, avgCol);
                }
            }
        }

        // Helper: resolve bottom & top vertex indices for a specific cell (gx, gy) at corner (vx, vy)
        void GetCellCornerVerts(int gx, int gy, int vx, int vy, out int bIdx, out int tIdx)
        {
            int cIdx = vy * vertCols + vx;
            if (!isPinchCorner[cIdx])
            {
                bIdx = botVertA[cIdx];
                tIdx = topVertA[cIdx];
                return;
            }

            // In pinch corners:
            // A belongs to top-row cell (gy == vy - 1: TL or TR)
            // B belongs to bottom-row cell (gy == vy: BL or BR)
            if (gy == vy - 1)
            {
                bIdx = botVertA[cIdx];
                tIdx = topVertA[cIdx];
            }
            else
            {
                bIdx = botVertB[cIdx];
                tIdx = topVertB[cIdx];
            }
        }

        // Emit top, bottom, and boundary side walls for every active cell
        // For cell (gx, gy):
        //   World SW (x0, y0) -> image corner (gx,     gy + 1)
        //   World SE (x1, y0) -> image corner (gx + 1, gy + 1)
        //   World NE (x1, y1) -> image corner (gx + 1, gy    )
        //   World NW (x0, y1) -> image corner (gx,     gy    )
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                if (!IsActive(gx, gy))
                    continue;

                GetCellCornerVerts(gx, gy, gx, gy + 1, out int b00, out int t00);     // SW
                GetCellCornerVerts(gx, gy, gx + 1, gy + 1, out int b10, out int t10); // SE
                GetCellCornerVerts(gx, gy, gx + 1, gy, out int b11, out int t11);     // NE
                GetCellCornerVerts(gx, gy, gx, gy, out int b01, out int t01);         // NW

                // Top face (+Z normal)
                mesh.Triangles.Add(new Tri(t00, t10, t11));
                mesh.Triangles.Add(new Tri(t00, t11, t01));

                // Bottom face (-Z normal)
                mesh.Triangles.Add(new Tri(b00, b11, b10));
                mesh.Triangles.Add(new Tri(b00, b01, b11));

                // South wall (-Y normal) -> neighbor is (gx, gy + 1)
                if (!IsActive(gx, gy + 1))
                {
                    mesh.Triangles.Add(new Tri(b00, b10, t10));
                    mesh.Triangles.Add(new Tri(b00, t10, t00));
                }

                // North wall (+Y normal) -> neighbor is (gx, gy - 1)
                if (!IsActive(gx, gy - 1))
                {
                    mesh.Triangles.Add(new Tri(b11, b01, t01));
                    mesh.Triangles.Add(new Tri(b11, t01, t11));
                }

                // West wall (-X normal) -> neighbor is (gx - 1, gy)
                if (!IsActive(gx - 1, gy))
                {
                    mesh.Triangles.Add(new Tri(b01, b00, t00));
                    mesh.Triangles.Add(new Tri(b01, t00, t01));
                }

                // East wall (+X normal) -> neighbor is (gx + 1, gy)
                if (!IsActive(gx + 1, gy))
                {
                    mesh.Triangles.Add(new Tri(b10, b11, t11));
                    mesh.Triangles.Add(new Tri(b10, t11, t10));
                }
            }
        }

        return mesh;
    }

    private static int AddVertex(TriangleMesh mesh, float x, float y, float z, RgbColor? color = null)
    {
        int idx = mesh.Vertices.Count;
        mesh.Vertices.Add(new Vec3(x, y, z));
        if (color.HasValue)
            mesh.VertexColors.Add(color.Value);
        return idx;
    }
}
