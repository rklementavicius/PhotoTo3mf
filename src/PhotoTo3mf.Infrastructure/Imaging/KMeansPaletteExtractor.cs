using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Imaging;

public static class KMeansPaletteExtractor
{
    public static List<FilamentSlot> Extract(IReadOnlyList<RgbColor> samples, int k)
    {
        k = Math.Clamp(k, 1, 4);
        if (samples.Count == 0)
        {
            return DefaultFallback(k);
        }

        // Subsample deterministically for speed (<15ms even on large photos)
        const int maxSamples = 12000;
        int stride = Math.Max(1, samples.Count / maxSamples);
        var subRgb = new List<RgbColor>(Math.Min(samples.Count, maxSamples + 1));
        var subLab = new List<CieLabColor>(Math.Min(samples.Count, maxSamples + 1));

        for (int i = 0; i < samples.Count; i += stride)
        {
            RgbColor c = samples[i];
            subRgb.Add(c);
            subLab.Add(CieLabColor.FromRgb(c));
        }

        int n = subLab.Count;
        var rng = new Random(42);

        // K-Means++ initialization in CIELAB
        var centroids = new CieLabColor[k];
        centroids[0] = subLab[rng.Next(n)];

        var minDistSq = new float[n];
        for (int c = 1; c < k; c++)
        {
            double totalWeight = 0;
            for (int i = 0; i < n; i++)
            {
                float best = float.MaxValue;
                for (int j = 0; j < c; j++)
                {
                    float d = CieLabColor.DeltaESquared(subLab[i], centroids[j]);
                    if (d < best) best = d;
                }
                minDistSq[i] = best;
                totalWeight += best;
            }

            if (totalWeight <= 1e-6)
            {
                centroids[c] = subLab[rng.Next(n)];
                continue;
            }

            double pick = rng.NextDouble() * totalWeight;
            double acc = 0;
            int chosenIdx = n - 1;
            for (int i = 0; i < n; i++)
            {
                acc += minDistSq[i];
                if (acc >= pick)
                {
                    chosenIdx = i;
                    break;
                }
            }
            centroids[c] = subLab[chosenIdx];
        }

        // Lloyd iterations
        var assignments = new int[n];
        var sumL = new double[k];
        var sumA = new double[k];
        var sumB = new double[k];
        var sumR = new double[k];
        var sumG = new double[k];
        var sumBl = new double[k];
        var counts = new int[k];

        for (int iter = 0; iter < 18; iter++)
        {
            Array.Clear(sumL);
            Array.Clear(sumA);
            Array.Clear(sumB);
            Array.Clear(sumR);
            Array.Clear(sumG);
            Array.Clear(sumBl);
            Array.Clear(counts);

            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                int bestCluster = 0;
                float bestDist = float.MaxValue;
                CieLabColor lab = subLab[i];

                for (int c = 0; c < k; c++)
                {
                    float d = CieLabColor.DeltaESquared(lab, centroids[c]);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestCluster = c;
                    }
                }

                if (assignments[i] != bestCluster)
                {
                    assignments[i] = bestCluster;
                    changed = true;
                }

                counts[bestCluster]++;
                sumL[bestCluster] += lab.L;
                sumA[bestCluster] += lab.A;
                sumB[bestCluster] += lab.B;
                sumR[bestCluster] += subRgb[i].R;
                sumG[bestCluster] += subRgb[i].G;
                sumBl[bestCluster] += subRgb[i].B;
            }

            for (int c = 0; c < k; c++)
            {
                if (counts[c] > 0)
                {
                    centroids[c] = new CieLabColor(
                        (float)(sumL[c] / counts[c]),
                        (float)(sumA[c] / counts[c]),
                        (float)(sumB[c] / counts[c]));
                }
            }

            if (!changed && iter > 2)
                break;
        }

        // Convert cluster means back to RGB and sort darkest -> lightest (ready for HueForge & clean ordering!)
        var extracted = new List<RgbColor>(k);
        for (int c = 0; c < k; c++)
        {
            if (counts[c] > 0)
            {
                extracted.Add(new RgbColor(
                    (byte)Math.Clamp(Math.Round(sumR[c] / counts[c]), 0, 255),
                    (byte)Math.Clamp(Math.Round(sumG[c] / counts[c]), 0, 255),
                    (byte)Math.Clamp(Math.Round(sumBl[c] / counts[c]), 0, 255)));
            }
        }

        extracted.Sort((a, b) => a.RelativeLuminance().CompareTo(b.RelativeLuminance()));

        var slots = new List<FilamentSlot>(extracted.Count);
        for (int i = 0; i < extracted.Count; i++)
        {
            RgbColor col = extracted[i];
            float lum = col.RelativeLuminance();
            // Estimate realistic PLA transmission distance: darker filaments are more opaque, whites are more translucent
            float estimatedTd = MathF.Round(0.5f + lum * 5.0f, 1);

            slots.Add(new FilamentSlot
            {
                SlotIndex = i + 1,
                Name = $"Spalva {i + 1} ({DescribeTone(lum)})",
                HexColor = col.ToHex(),
                TransmissionDistanceMm = estimatedTd,
                SwapHeightMm = 0f, // Auto-computed in HueForge mode
                ReliefHeightMm = MathF.Round(0.4f + i * 0.4f, 2),
                Enabled = true
            });
        }

        return slots;
    }

    private static string DescribeTone(float lum) => lum switch
    {
        < 0.12f => "Tamsi",
        < 0.35f => "Vid. tamsi",
        < 0.70f => "Vid. šviesi",
        _ => "Šviesi"
    };

    private static List<FilamentSlot> DefaultFallback(int k)
    {
        var defaults = new[]
        {
            ("#18181B", "Juoda PLA", 0.5f),
            ("#3B82F6", "Mėlyna PLA", 2.5f),
            ("#F59E0B", "Geltona PLA", 4.0f),
            ("#F8FAFC", "Balta PLA", 5.5f)
        };

        var result = new List<FilamentSlot>(k);
        for (int i = 0; i < k; i++)
        {
            result.Add(new FilamentSlot
            {
                SlotIndex = i + 1,
                Name = defaults[i].Item2,
                HexColor = defaults[i].Item1,
                TransmissionDistanceMm = defaults[i].Item3,
                ReliefHeightMm = MathF.Round(0.4f + i * 0.4f, 2),
                Enabled = true
            });
        }
        return result;
    }
}
