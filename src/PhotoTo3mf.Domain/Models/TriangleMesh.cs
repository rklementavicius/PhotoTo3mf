namespace PhotoTo3mf.Domain.Models;

public readonly record struct Vec3(float X, float Y, float Z);

public readonly record struct Tri(int V0, int V1, int V2);

public sealed record ManifoldCheckResult(
    bool IsWatertight,
    int VertexCount,
    int TriangleCount,
    int BoundaryEdges,
    int NonManifoldEdges,
    int DegenerateTriangles,
    double SignedVolumeMm3);

public sealed class TriangleMesh
{
    public int SlotIndex { get; init; } = 1;
    public string Name { get; init; } = "Part";
    public string Material { get; init; } = "PLA";
    public string HexColor { get; init; } = "#FFFFFF";
    public List<Vec3> Vertices { get; } = [];
    public List<RgbColor> VertexColors { get; } = [];
    public List<Tri> Triangles { get; } = [];

    public ManifoldCheckResult VerifyManifold()
    {
        var directedEdges = new Dictionary<(int, int), int>(Triangles.Count * 3);
        int degenerate = 0;
        double signedVolume6 = 0;

        foreach (Tri t in Triangles)
        {
            if (t.V0 == t.V1 || t.V1 == t.V2 || t.V2 == t.V0)
            {
                degenerate++;
                continue;
            }

            Vec3 a = Vertices[t.V0];
            Vec3 b = Vertices[t.V1];
            Vec3 c = Vertices[t.V2];

            // Cross product check for zero area
            double abx = b.X - a.X, aby = b.Y - a.Y, abz = b.Z - a.Z;
            double acx = c.X - a.X, acy = c.Y - a.Y, acz = c.Z - a.Z;
            double cx = aby * acz - abz * acy;
            double cy = abz * acx - abx * acz;
            double cz = abx * acy - aby * acx;
            if (cx * cx + cy * cy + cz * cz < 1e-14)
            {
                degenerate++;
            }

            // 6 * signed volume of tetrahedron (O, a, b, c)
            signedVolume6 += a.X * (b.Y * c.Z - b.Z * c.Y)
                           + a.Y * (b.Z * c.X - b.X * c.Z)
                           + a.Z * (b.X * c.Y - b.Y * c.X);

            AddEdge(directedEdges, t.V0, t.V1);
            AddEdge(directedEdges, t.V1, t.V2);
            AddEdge(directedEdges, t.V2, t.V0);
        }

        int boundaryEdges = 0;
        int nonManifoldEdges = 0;

        foreach (var kvp in directedEdges)
        {
            var (u, v) = kvp.Key;
            int count = kvp.Value;
            if (count > 1)
            {
                nonManifoldEdges += count - 1;
            }

            if (!directedEdges.TryGetValue((v, u), out int twinCount) || twinCount != 1)
            {
                if (twinCount == 0)
                    boundaryEdges++;
                else if (twinCount > 1)
                    nonManifoldEdges++;
            }
        }

        double signedVolume = signedVolume6 / 6.0;
        bool watertight = Triangles.Count > 0
                          && boundaryEdges == 0
                          && nonManifoldEdges == 0
                          && degenerate == 0
                          && signedVolume > 0;

        return new ManifoldCheckResult(
            watertight,
            Vertices.Count,
            Triangles.Count,
            boundaryEdges,
            nonManifoldEdges,
            degenerate,
            signedVolume);
    }

    private static void AddEdge(Dictionary<(int, int), int> map, int u, int v)
    {
        if (map.TryGetValue((u, v), out int existing))
            map[(u, v)] = existing + 1;
        else
            map[(u, v)] = 1;
    }
}
