namespace PhotoTo3mf.Domain.Enums;

public enum ConversionMode
{
    FlatMultiColor = 0,
    ReliefMultiColor = 1,
    HueForgeLayered = 2
}

public enum DitheringMode
{
    None = 0,
    FloydSteinberg = 1,
    OrderedBayer = 2
}

public enum ShapeFrame
{
    Rectangle = 0,
    RoundedRectangle = 1,
    Circle = 2,
    Silhouette = 3,
    Bookmark = 4,
    ChristmasOrnament = 5,
    OrnamentStar = 6,
    OrnamentTree = 7,
    OrnamentHeart = 8,
    OrnamentBell = 9,
    OrnamentSnowflake = 10
}

public enum HueForgeMappingMode
{
    Luminance = 0,
    ColorAware = 1
}
