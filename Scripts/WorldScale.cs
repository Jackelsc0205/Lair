namespace Lair;

// The shared conversion between the game's feet (the unit every Echelon
// range, reach, and radius is written in) and the battlefield's pixels.
public static class WorldScale
{
    public const float PixelsPerFoot = 7f;

    public static float FeetToPixels(float feet) => feet * PixelsPerFoot;
}
