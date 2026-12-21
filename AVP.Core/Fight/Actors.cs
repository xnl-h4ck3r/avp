using SkiaSharp;

namespace Avp.Core;

public enum Side { Alien, Predator }

internal enum Pose { Walk, Attack1, Attack2, Attack3, Guard, Raise, Thrust, Drag, Dead }

internal sealed class Fighter
{
    public required Side Side;
    public required SpriteSet.Character Art;
    public required SKColor Blood;

    public float X, Y;              // body center; height above the floor
    public float PrevX, PrevY, PrevLean;
    public float TargetX, Speed;    // glide, applied every tick
    public int Dir = 1;             // +1 faces right
    public Pose Pose;
    public float Lean;              // degrees, eases back upright by itself
    public bool HoldLean;
    public float Stride;            // units walked: drives the leg cycle
    public int Flash;
    public float Cloak;             // 0 visible .. 1 fully cloaked
    public float CloakTarget;
    public float Hp = 1, GhostHp = 1;
    public int RoundsWon;
    public bool Cannon;             // shoulder cannon deployed

    public bool Down => Pose == Pose.Dead;

    public SpriteSet.Frame Frame => Pose switch
    {
        Pose.Attack1 => Art.Attack[0],
        Pose.Attack2 => Art.Attack[1],
        Pose.Attack3 => Art.Attack[2],
        Pose.Guard => Art.Guard,
        Pose.Raise => Art.Raise,
        Pose.Thrust => Art.Walk[4],
        Pose.Dead => Art.Dead,
        Pose.Drag => Art.Drag[(int)(Stride / 9) % Art.Drag.Length],
        _ => Art.Walk[(int)(Stride / 6) % Art.Walk.Length],
    };

    /// <summary>Stage position of a point given in the frame's own units,
    /// following facing and lean so it stays glued to the sprite.</summary>
    public SKPoint At(SKPoint p)
    {
        var f = Frame;
        float dx = (p.X - f.BodyX) * Dir, dy = p.Y - f.H;
        float rad = Lean * MathF.PI / 180;
        return new(X + dx * MathF.Cos(rad) - dy * MathF.Sin(rad),
                   -Y + dx * MathF.Sin(rad) + dy * MathF.Cos(rad));
    }

    public SKPoint HeadPos => At(Frame.Head);
    public SKPoint MouthPos => At(Frame.Mouth);
    public SKPoint ChestPos => new(X, -Y - Frame.H * 0.6f);
    public SKPoint CannonPos => At(new(Frame.Head.X - 12, Frame.Head.Y + 6));
    /// <summary>Tip of the alien's tail: the back edge of the frame.</summary>
    public SKPoint TailTip => At(new(2, Frame.H * 0.45f));

    public void HaltHere() => TargetX = X;
}

internal enum ShotKind { Plasma, Disc, Acid }

internal sealed class Shot
{
    public ShotKind Kind;
    public float X, Y, PrevX, PrevY, Vx, Vy, Gravity;   // y is negative-up
    public int Age;
}

internal enum BitKind { Blood, Spark, Smoke, Ember }

internal struct Bit
{
    public float X, Y, Vx, Vy, Size;
    public int Life, MaxLife;
    public SKColor Color;
    public BitKind Kind;
}

internal enum FxKind { Star, BigStar, Ring, Dust, Flash }

internal struct Fx
{
    public float X, Y;
    public int Dir, Age;
    public FxKind Kind;
    public readonly int MaxAge => Kind switch
    {
        FxKind.BigStar => 10, FxKind.Ring => 9, FxKind.Dust => 9, FxKind.Flash => 5, _ => 6,
    };
}

internal struct Stain
{
    public float X, W;
    public SKColor Color;
    public int Age;
    public const int MaxAge = 700;  // ~42 s
}

internal sealed class Caption
{
    public required string Text;
    public string? Sub;
    public SKColor Top, Bottom;
    public int Age, Life;
    public float Size = 4;
}
