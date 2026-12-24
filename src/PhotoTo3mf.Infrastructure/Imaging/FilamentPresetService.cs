using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Domain.Models;

namespace PhotoTo3mf.Infrastructure.Imaging;

public sealed class FilamentPresetService : IFilamentPresetService
{
    private static readonly IReadOnlyList<FilamentCatalogItem> Catalog =
    [
        // === PLA & PLA Matte & PLA Silk ===
        new("pla-black", "Juoda", "PLA", "#141417", 0.5f, "Bazė"),
        new("pla-matte-charcoal", "Anglies Juoda Matte", "PLA Matte", "#1F2126", 0.4f, "Bazė"),
        new("pla-dark-gray", "Tamsiai Pilka", "PLA", "#4B5563", 1.7f, "Bazė"),
        new("pla-silver-gray", "Šviesiai Pilka", "PLA", "#9CA3AF", 3.0f, "Bazė"),
        new("pla-white", "Šaltai Balta", "PLA", "#F8FAFC", 5.5f, "Bazė"),
        new("pla-ivory", "Dramblio Kaulo / Šilta Balta", "PLA Matte", "#FAF3E0", 4.6f, "Bazė"),

        new("pla-dark-brown", "Tamsiai Ruda", "PLA", "#5C3A21", 1.5f, "Žemė / Oda"),
        new("pla-caramel", "Karamelinė Ruda", "PLA", "#9A6338", 2.4f, "Žemė / Oda"),
        new("pla-beige-skin", "Smėlio / Kūno", "PLA Matte", "#DFB48C", 3.4f, "Žemė / Oda"),
        new("pla-terracotta", "Terakota", "PLA Matte", "#C25E44", 2.2f, "Žemė / Oda"),

        new("pla-crimson", "Vyšninė / Tamsiai Raudona", "PLA", "#991B1B", 1.8f, "Šiltos"),
        new("pla-red", "Raudona", "PLA", "#DC2626", 2.6f, "Šiltos"),
        new("pla-coral", "Koralinė", "PLA", "#FB7185", 3.6f, "Šiltos"),
        new("pla-pink", "Rožinė", "PLA", "#EC4899", 3.2f, "Šiltos"),
        new("pla-orange", "Oranžinė", "PLA", "#F97316", 3.5f, "Šiltos"),
        new("pla-yellow", "Geltona", "PLA", "#FACC15", 4.5f, "Šiltos"),
        new("pla-silk-gold", "Auksinė Silk", "PLA Silk", "#D4AF37", 1.9f, "Šiltos"),
        new("pla-silk-copper", "Varinė Silk", "PLA Silk", "#B87333", 1.6f, "Šiltos"),

        new("pla-forest-green", "Miško Žalia", "PLA", "#166534", 1.6f, "Šaltos"),
        new("pla-green", "Žalia", "PLA", "#16A34A", 2.5f, "Šaltos"),
        new("pla-lime", "Salotinė", "PLA", "#84CC16", 3.8f, "Šaltos"),
        new("pla-mint", "Mėtų", "PLA Matte", "#2DD4BF", 3.8f, "Šaltos"),
        new("pla-cyan", "Žydra (Cyan)", "PLA", "#06B6D4", 3.5f, "Šaltos"),
        new("pla-sky-blue", "Dangaus Mėlyna", "PLA", "#38BDF8", 3.9f, "Šaltos"),
        new("pla-blue", "Mėlyna", "PLA", "#2563EB", 2.3f, "Šaltos"),
        new("pla-navy", "Tamsiai Mėlyna (Navy)", "PLA", "#1E3A8A", 1.3f, "Šaltos"),
        new("pla-purple", "Violetinė", "PLA", "#7C3AED", 2.2f, "Šaltos"),
        new("pla-lavender", "Levandų", "PLA Matte", "#C084FC", 3.6f, "Šaltos"),
        new("pla-silk-silver", "Sidabrinė Silk", "PLA Silk", "#CBD5E1", 2.4f, "Bazė"),

        // === PETG (natūraliai blizgesnis ir pralaidesnis šviesai - didesnis TD!) ===
        new("petg-black", "PETG Juoda", "PETG", "#111317", 0.9f, "Bazė"),
        new("petg-dark-gray", "PETG Tamsiai Pilka", "PETG", "#3F4652", 2.6f, "Bazė"),
        new("petg-light-gray", "PETG Šviesiai Pilka", "PETG", "#94A3B8", 4.5f, "Bazė"),
        new("petg-white", "PETG Balta", "PETG", "#F8FAFC", 7.2f, "Bazė"),
        new("petg-clear", "PETG Skaidri (Natural)", "PETG", "#E2E8F0", 11.0f, "Bazė"),
        new("petg-brown", "PETG Ruda", "PETG", "#6B4226", 2.8f, "Žemė / Oda"),
        new("petg-beige", "PETG Smėlio", "PETG", "#D6B28D", 4.8f, "Žemė / Oda"),
        new("petg-red", "PETG Raudona", "PETG", "#DC2626", 4.2f, "Šiltos"),
        new("petg-orange", "PETG Oranžinė", "PETG", "#EA580C", 5.0f, "Šiltos"),
        new("petg-yellow", "PETG Geltona", "PETG", "#EAB308", 6.2f, "Šiltos"),
        new("petg-pink", "PETG Rožinė", "PETG", "#EC4899", 5.0f, "Šiltos"),
        new("petg-green", "PETG Žalia", "PETG", "#15803D", 3.8f, "Šaltos"),
        new("petg-cyan", "PETG Žydra (Cyan)", "PETG", "#0EA5E9", 5.4f, "Šaltos"),
        new("petg-blue", "PETG Mėlyna", "PETG", "#1D4ED8", 3.6f, "Šaltos"),
        new("petg-purple", "PETG Violetinė", "PETG", "#6D28D9", 3.5f, "Šaltos")
    ];

    private static readonly IReadOnlyList<FilamentPreset> Presets =
    [
        new(
            "hueforge-2color-bw",
            "Grayscale 2 Spalvos (Juoda + Balta PLA)",
            "HueForge",
            "PLA",
            "Klasikinis 2 spalvų HueForge — tik 1 spalvos keitimas (Juoda apačioje → Balta viršuje, 20+ pilkų atspalvių).",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#141417", TransmissionDistanceMm = 0.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f, Enabled = true },
                new() { SlotIndex = 2, Name = "Balta", Material = "PLA", HexColor = "#F8FAFC", TransmissionDistanceMm = 4.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.8f, Enabled = true },
                new() { SlotIndex = 3, Name = "Pilka", Material = "PLA", HexColor = "#9CA3AF", TransmissionDistanceMm = 3.0f, SwapHeightMm = 0f, ReliefHeightMm = 1.2f, Enabled = false },
                new() { SlotIndex = 4, Name = "Smėlio", Material = "PLA", HexColor = "#DFB48C", TransmissionDistanceMm = 3.4f, SwapHeightMm = 0f, ReliefHeightMm = 1.6f, Enabled = false }
            ]),
        new(
            "hueforge-portrait-sepia",
            "Portretas / Šilta Sepija (4 spalvos PLA)",
            "HueForge",
            "PLA",
            "Geriausias žmonių ir augintinių portretams (Juoda → Ruda → Smėlio → Balta).",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#141417", TransmissionDistanceMm = 0.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "Ruda", Material = "PLA", HexColor = "#6B4226", TransmissionDistanceMm = 1.8f, SwapHeightMm = 0f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "Smėlio / Kūno", Material = "PLA Matte", HexColor = "#DFB48C", TransmissionDistanceMm = 3.0f, SwapHeightMm = 0f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#FFFFFF", TransmissionDistanceMm = 3.8f, SwapHeightMm = 0f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "hueforge-classic-bw",
            "Classic Noir / Nespalvota (PLA)",
            "HueForge",
            "PLA",
            "Fotorealistinis nespalvotas portretas arba architektūra (Juoda → Tamsiai pilka → Šviesiai pilka → Balta).",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#141417", TransmissionDistanceMm = 0.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "Tamsiai Pilka", Material = "PLA", HexColor = "#4B5563", TransmissionDistanceMm = 1.7f, SwapHeightMm = 0.88f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "Šviesiai Pilka", Material = "PLA", HexColor = "#9CA3AF", TransmissionDistanceMm = 3.0f, SwapHeightMm = 1.36f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#F8FAFC", TransmissionDistanceMm = 5.5f, SwapHeightMm = 1.84f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "hueforge-sunset",
            "Warm Sunset (PLA)",
            "HueForge",
            "PLA",
            "Šilti saulėlydžio atspalviai (Juoda → Raudona → Oranžinė/Geltona → Balta).",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#18181B", TransmissionDistanceMm = 0.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "Raudona", Material = "PLA", HexColor = "#B91C1C", TransmissionDistanceMm = 2.6f, SwapHeightMm = 0.88f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "Geltona", Material = "PLA", HexColor = "#F59E0B", TransmissionDistanceMm = 4.2f, SwapHeightMm = 1.36f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#FFFBEB", TransmissionDistanceMm = 5.5f, SwapHeightMm = 1.84f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "hueforge-ocean",
            "Deep Ocean / Cyber Blue (PLA)",
            "HueForge",
            "PLA",
            "Šalti mėlyni/žydri atspalviai peizažams ir sci-fi paveikslams.",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#0F172A", TransmissionDistanceMm = 0.5f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "Mėlyna", Material = "PLA", HexColor = "#1D4ED8", TransmissionDistanceMm = 2.3f, SwapHeightMm = 0.88f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "Žydra (Cyan)", Material = "PLA", HexColor = "#38BDF8", TransmissionDistanceMm = 3.8f, SwapHeightMm = 1.36f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#F8FAFC", TransmissionDistanceMm = 5.5f, SwapHeightMm = 1.84f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "petg-classic-bw",
            "PETG Classic Grayscale (Atsparus lauko)",
            "HueForge",
            "PETG",
            "Tvirtas, karščiui ir UV atsparus PETG nespalvotas sluoksniavimas su tiksliu PETG permatomumu (TD).",
            [
                new() { SlotIndex = 1, Name = "PETG Juoda", Material = "PETG", HexColor = "#111317", TransmissionDistanceMm = 0.9f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "PETG Tamsiai Pilka", Material = "PETG", HexColor = "#3F4652", TransmissionDistanceMm = 2.6f, SwapHeightMm = 0.88f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "PETG Šviesiai Pilka", Material = "PETG", HexColor = "#94A3B8", TransmissionDistanceMm = 4.5f, SwapHeightMm = 1.36f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "PETG Balta", Material = "PETG", HexColor = "#F8FAFC", TransmissionDistanceMm = 7.2f, SwapHeightMm = 1.84f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "petg-vivid-4",
            "PETG Padėkliukams / Lauko ženklams",
            "Flat / Relief",
            "PETG",
            "4 ryškios karščiui atsparios PETG spalvos (puodelių padėkliukams, automobilio pakabukams, lauko lentelėms).",
            [
                new() { SlotIndex = 1, Name = "PETG Juoda", Material = "PETG", HexColor = "#111317", TransmissionDistanceMm = 0.9f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 2, Name = "PETG Mėlyna", Material = "PETG", HexColor = "#1D4ED8", TransmissionDistanceMm = 3.6f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 3, Name = "PETG Oranžinė", Material = "PETG", HexColor = "#EA580C", TransmissionDistanceMm = 5.0f, ReliefHeightMm = 0.5f },
                new() { SlotIndex = 4, Name = "PETG Balta", Material = "PETG", HexColor = "#F8FAFC", TransmissionDistanceMm = 7.2f, ReliefHeightMm = 0.4f }
            ]),
        new(
            "petg-ocean-glass",
            "PETG Skaidrus Vandenynas",
            "HueForge",
            "PETG",
            "Švelnūs stikliniai PETG perėjimai su skaidriu viršutiniu sluoksniu.",
            [
                new() { SlotIndex = 1, Name = "PETG Juoda", Material = "PETG", HexColor = "#111317", TransmissionDistanceMm = 0.9f, SwapHeightMm = 0f, ReliefHeightMm = 0.4f },
                new() { SlotIndex = 2, Name = "PETG Mėlyna", Material = "PETG", HexColor = "#1D4ED8", TransmissionDistanceMm = 3.6f, SwapHeightMm = 0.88f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 3, Name = "PETG Žydra", Material = "PETG", HexColor = "#0EA5E9", TransmissionDistanceMm = 5.4f, SwapHeightMm = 1.36f, ReliefHeightMm = 1.2f },
                new() { SlotIndex = 4, Name = "PETG Skaidri", Material = "PETG", HexColor = "#E2E8F0", TransmissionDistanceMm = 11.0f, SwapHeightMm = 1.84f, ReliefHeightMm = 1.6f }
            ]),
        new(
            "flat-anycubic-starter",
            "Anycubic ACE Pro Starter (PLA)",
            "Flat / Relief",
            "PLA",
            "Populiariausias 4 standartinių PLA ričių komplektas (Juoda, Mėlyna, Raudona, Balta).",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#141417", TransmissionDistanceMm = 0.5f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 2, Name = "Mėlyna", Material = "PLA", HexColor = "#2563EB", TransmissionDistanceMm = 2.3f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 3, Name = "Raudona", Material = "PLA", HexColor = "#DC2626", TransmissionDistanceMm = 2.6f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#F8FAFC", TransmissionDistanceMm = 5.5f, ReliefHeightMm = 0.4f }
            ]),
        new(
            "flat-pop-art",
            "Pop-Art / Comic (PLA)",
            "Flat / Relief",
            "PLA",
            "Ryškus 4 spalvų rinkinys logotipams, padėkliukams, pakabukams ir komiksams.",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#111827", TransmissionDistanceMm = 0.5f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 2, Name = "Raudona", Material = "PLA", HexColor = "#DC2626", TransmissionDistanceMm = 2.6f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 3, Name = "Geltona", Material = "PLA", HexColor = "#FACC15", TransmissionDistanceMm = 4.5f, ReliefHeightMm = 0.5f },
                new() { SlotIndex = 4, Name = "Balta", Material = "PLA", HexColor = "#FFFFFF", TransmissionDistanceMm = 5.5f, ReliefHeightMm = 0.4f }
            ]),
        new(
            "flat-lithuania",
            "Lietuvos trispalvė + Juoda (PLA)",
            "Flat / Relief",
            "PLA",
            "Geltona, Žalia, Raudona ir Juoda kontūrams / pagrindui.",
            [
                new() { SlotIndex = 1, Name = "Juoda", Material = "PLA", HexColor = "#141417", TransmissionDistanceMm = 0.5f, ReliefHeightMm = 0.8f },
                new() { SlotIndex = 2, Name = "Žalia", Material = "PLA", HexColor = "#006A44", TransmissionDistanceMm = 2.2f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 3, Name = "Raudona", Material = "PLA", HexColor = "#C1272D", TransmissionDistanceMm = 2.6f, ReliefHeightMm = 0.6f },
                new() { SlotIndex = 4, Name = "Geltona", Material = "PLA", HexColor = "#FDB913", TransmissionDistanceMm = 4.5f, ReliefHeightMm = 0.5f }
            ])
    ];

    public IReadOnlyList<FilamentPreset> GetPresets() => Presets;
    public IReadOnlyList<FilamentCatalogItem> GetCatalog() => Catalog;
}
