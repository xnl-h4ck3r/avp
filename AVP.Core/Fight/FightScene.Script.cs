using SkiaSharp;

namespace Avp.Core;

// The choreography. Every method returning IEnumerator<Step> is a script:
// `yield return 5` waits five ticks, `yield return Run(...)` plays another.
public sealed partial class FightScene
{
    private const float SwingReach = 58;    // body-to-body distance of a clean hit
    private const float Standoff = 84;      // where they circle between exchanges
    private const float StageHalf = 210;    // the brawl stays within this of center

    private static Step Run(IEnumerator<Step> sub) => new(0, sub);
    private static int SignOr(float v, int ifZero) => v == 0 ? ifZero : Math.Sign(v);

    // ---------- the show ----------

    private IEnumerator<Step> Show()
    {
        // Work backwards from the deadline: the exit must be complete by then.
        const int finale = 150;             // finish-it, finisher, death, victory
        float exitDist = _w / 2 + 230;
        int exitTicks = (int)Math.Min(exitDist / 1.6f, 240);
        int walkIn = (int)Math.Clamp(_deadline * 0.12, 30, 100);
        int fightEnd = Math.Max(walkIn + 40, _deadline - finale - exitTicks - 12);

        yield return Run(WalkIn(walkIn));
        _hud = true;

        int span = fightEnd - _tick;
        double seconds = span * TickSeconds;
        int rounds = seconds < 60 ? 1 : seconds < 200 ? 3 : 5;
        _roundsToWin = rounds / 2 + 1;

        // it always goes to the decider: split the earlier rounds evenly
        var order = Enumerable.Range(0, rounds - 1)
            .Select(i => i % 2 == 0 ? _winner : _loser).OrderBy(_ => _rng.Next()).ToList();
        order.Add(_winner);

        int start = _tick;
        for (int i = 0; i < rounds; i++)
        {
            bool last = i == rounds - 1;
            int end = start + span * (i + 1) / rounds;
            yield return Run(Round(i + 1, last, rounds, order[i], end));
        }

        yield return Run(Finisher());
        yield return Run(Victory());
        yield return Run(DragOff(exitDist));
    }

    private IEnumerator<Step> WalkIn(int ticks)
    {
        _logoFrom = _tick;
        float travel = Center - Standoff / 2 + 90;
        foreach (var f in _both) f.Speed = travel / ticks;
        _alien.TargetX = Center - Standoff / 2;
        _pred.TargetX = Center + Standoff / 2;
        yield return Math.Max(1, ticks - 14);
        _audio.Play("roar_alien");
        yield return 14;
        _logoTo = _tick;
    }

    private IEnumerator<Step> Round(int number, bool last, int rounds, Fighter winner, int end)
    {
        var loser = Other(winner);
        foreach (var f in _both)
        {
            f.Pose = Pose.Walk;
            f.CloakTarget = 0;
            f.Speed = 4;
            f.HoldLean = false;
        }
        // reset to marks on whichever side they ended up
        int side = SignOr(_pred.X - _alien.X, 1);
        _alien.TargetX = Center - side * Standoff / 2;
        _pred.TargetX = Center + side * Standoff / 2;
        Face();
        _combo = 0;

        if (end - _tick > 60)
        {
            _roundLoser = null;
            foreach (var f in _both) f.Hp = f.GhostHp = 1;
            Say(rounds == 1 ? "GET READY" : last ? "FINAL ROUND" : $"ROUND {number}", 20, Gold, Orange);
            yield return 21;
            Face();
            Say("FIGHT!", 10, Red, DarkRed, 4.5f);
            yield return 6;
        }

        _roundLoser = loser;
        _roundStart = _tick;
        _roundEnd = end - (last ? 4 : 52);
        _roundWinnerHp = 0.14f + R() * 0.4f;
        while (_tick < _roundEnd - 24)
        {
            Face();
            yield return Run(Exchange());
        }

        if (last) yield break;
        yield return Run(KnockOut(winner, loser));
    }

    /// <summary>Close a non-final round: one big hit, a count, back up.</summary>
    private IEnumerator<Step> KnockOut(Fighter w, Fighter l)
    {
        l.CloakTarget = w.CloakTarget = 0;
        Face();
        yield return Run(CloseIn(w, SwingReach));
        w.Pose = Pose.Attack1; yield return 2;
        w.Pose = Pose.Attack2; yield return 2;
        w.Pose = Pose.Attack3;
        l.Hp = 0;
        l.Flash = 5;
        Impact(w, l, heavy: true);
        AddFx(FxKind.BigStar, l.ChestPos, w.Dir);
        _audio.Play(l == _alien ? "death_alien" : "pain_pred");
        Shake(3, 6);
        w.RoundsWon++;

        // fly back and land flat
        for (int i = 0; i < 7; i++)
        {
            Shove(l, 5 * w.Dir);
            l.Y = 20 * MathF.Sin(MathF.PI * (i + 1) / 7);
            l.HoldLean = true;
            l.Lean = 10 * (i + 1) * w.Dir;
            yield return 1;
        }
        l.Y = 0; l.Lean = l.PrevLean = 0; l.HoldLean = false;
        l.Pose = Pose.Dead;
        AddFx(FxKind.Dust, new(l.X, -2), w.Dir);
        AddFx(FxKind.Dust, new(l.X, -2), -w.Dir);
        Shake(2);
        Say("K.O.", 22, Red, DarkRed, 5);
        yield return 6;
        w.Pose = Pose.Raise;
        _audio.Play(w == _pred ? "roar_pred" : "roar_alien");
        yield return 16;
        w.Pose = Pose.Walk;
        l.Flash = 3;
        l.Pose = Pose.Walk;     // back on its feet
        l.HaltHere();
        yield return 3;
    }

    // ---------- fighting ----------

    private IEnumerator<Step> Exchange()
    {
        // pick at random, but keep both sides busy
        bool alien = _rng.Next(2) == 0;
        int roll = _rng.Next(100);
        if (roll < 12) return Circle();
        if (roll < 22) return Clash();
        if (alien)
            return _rng.Next(100) switch
            {
                < 30 => Swing(_alien, 1),
                < 48 => Swing(_alien, 3),
                < 70 => Pounce(),
                < 85 => TailWhip(),
                _ => AcidSpit(),
            };
        return _rng.Next(100) switch
        {
            < 26 => Swing(_pred, 1),
            < 44 => Swing(_pred, 3),
            < 62 => SpearThrust(),
            < 76 => PlasmaBolt(),
            < 89 => SmartDisc(),
            _ => CloakAmbush(),
        };
    }

    private void Face()
    {
        _alien.Dir = _alien.X < _pred.X ? 1 : -1;
        _pred.Dir = -_alien.Dir;
    }

    private void Shove(Fighter f, float dx)
    {
        f.X = Math.Clamp(f.X + dx, Center - StageLimit, Center + StageLimit);
        f.HaltHere();
    }

    private float StageLimit => Math.Min(StageHalf, _w / 2 - 60);

    private void Glide(Fighter f, float x, float speed)
    {
        f.TargetX = Math.Clamp(x, Center - StageLimit, Center + StageLimit);
        f.Speed = speed;
    }

    private IEnumerator<Step> CloseIn(Fighter a, float reach, float speed = 6)
    {
        var v = Other(a);
        for (int i = 0; i < 40 && Dist > reach + 1; i++)
        {
            Glide(a, v.X - a.Dir * reach, speed);
            yield return 1;
        }
        a.HaltHere();
    }

    /// <summary>Back off until there is room for a ranged attack.</summary>
    private IEnumerator<Step> OpenUp(Fighter a, float gap)
    {
        var v = Other(a);
        for (int i = 0; i < 26 && Dist < gap; i++)
        {
            // against the edge of the stage, make the other one give ground
            bool cornered = Math.Abs(a.X - a.Dir * 6 - Center) > StageLimit;
            if (cornered) Glide(v, v.X - v.Dir * 6, 5); else Glide(a, a.X - a.Dir * 6, 5);
            yield return 1;
        }
        a.HaltHere();
        v.HaltHere();
    }

    private IEnumerator<Step> Circle()
    {
        float shift = (R() - 0.5f) * 60;
        float gap = Standoff + R() * 26;
        float mid = Math.Clamp((_alien.X + _pred.X) / 2 + shift, Center - 90, Center + 90);
        Glide(_alien, mid - _alien.Dir * gap / 2, 2.4f);
        Glide(_pred, mid - _pred.Dir * gap / 2, 2.4f);
        yield return _rng.Next(8, 18);
    }

    private IEnumerator<Step> Swing(Fighter a, int hits)
    {
        var v = Other(a);
        yield return Run(CloseIn(a, SwingReach));
        for (int h = 0; h < hits; h++)
        {
            a.Pose = Pose.Attack1; yield return h == 0 ? 3 : 1;
            a.Pose = Pose.Attack2; yield return 2;
            a.Pose = Pose.Attack3;
            Shove(a, Math.Min(8, Math.Max(0, Dist - 44)) * a.Dir);
            Strike(a, v, heavy: h == hits - 1);
            yield return 3;
            if (Dist > SwingReach + 10) Shove(a, (Dist - SwingReach) * a.Dir);
        }
        yield return 1;
        a.Pose = v.Pose = Pose.Walk;
        yield return _rng.Next(3, 9);
    }

    private IEnumerator<Step> Clash()
    {
        yield return Run(CloseIn(_alien, SwingReach + 8));
        foreach (var f in _both) f.Pose = Pose.Attack1;
        yield return 3;
        foreach (var f in _both) f.Pose = Pose.Attack2;
        yield return 2;
        foreach (var f in _both) f.Pose = Pose.Attack3;
        var mid = new SKPoint((_alien.X + _pred.X) / 2, -58);
        Sparks(mid, 34);
        AddFx(FxKind.Star, mid, 1);
        AddFx(FxKind.Flash, mid, 1);
        _audio.Play("hit1");
        Shake(2.5f);
        for (int i = 5; i > 0; i--)
        {
            Shove(_alien, -_alien.Dir * i);
            Shove(_pred, -_pred.Dir * i);
            yield return 1;
        }
        foreach (var f in _both) f.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> Pounce()
    {
        yield return Run(OpenUp(_alien, 105));
        Face();
        _alien.Pose = Pose.Attack1;
        _alien.HoldLean = true;
        _alien.Lean = -6 * _alien.Dir;
        yield return 4;
        // sometimes sail right over and strike from behind
        bool over = _rng.Next(3) == 0;
        float from = _alien.X;
        float to = Math.Clamp(over ? _pred.X + _alien.Dir * SwingReach : _pred.X - _alien.Dir * 44,
            Center - StageLimit, Center + StageLimit);
        const int air = 9;
        _alien.Pose = Pose.Walk;
        for (int i = 1; i <= air; i++)
        {
            float t = i / (float)air;
            _alien.X = from + (to - from) * t;
            _alien.HaltHere();
            _alien.Y = (over ? 62 : 38) * MathF.Sin(MathF.PI * t);
            _alien.Lean = (t - 0.5f) * 40 * _alien.Dir;
            if (!over && i == air - 1) _alien.Pose = Pose.Attack3;
            yield return 1;
        }
        _alien.Y = 0;
        _alien.HoldLean = false;
        Face();
        AddFx(FxKind.Dust, new(_alien.X, -2), _alien.Dir);
        if (over) { _alien.Pose = Pose.Attack2; yield return 2; }
        _alien.Pose = Pose.Attack3;
        Strike(_alien, _pred, heavy: true, canGuard: false);
        yield return 5;
        _alien.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> TailWhip()
    {
        yield return Run(CloseIn(_alien, 82));
        int toward = _alien.Dir;
        _alien.Pose = Pose.Attack2;
        yield return 2;
        _alien.Dir = -toward;               // spin: the tail leads
        _alien.Pose = Pose.Walk;
        _alien.HoldLean = true;
        _alien.Lean = -14 * toward;         // tail up
        yield return 2;
        for (int i = 0; i < 2; i++) { Shove(_alien, 7 * toward); yield return 1; }
        Hurt(_alien, _pred, new(_pred.X - 8 * toward, -46), toward, heavy: true);
        yield return 4;
        _alien.HoldLean = false;
        Face();
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> AcidSpit()
    {
        yield return Run(OpenUp(_alien, 130));
        Face();
        _alien.Pose = Pose.Attack2;
        yield return 4;
        _alien.Pose = Pose.Attack3;
        _audio.Play("bite");
        var m = _alien.MouthPos;
        var shot = Fire1(ShotKind.Acid, m, 11 * _alien.Dir, -3.2f, 0.42f);
        while (Math.Abs(shot.X - m.X) < Math.Abs(_pred.X - m.X) - 8 && shot.Y < -4) yield return 1;
        _shots.Remove(shot);
        var at = new SKPoint(shot.X, Math.Min(shot.Y, -6));
        Splatter(at, 26, _alien.Dir, AcidBlood);
        AddStain(_pred.X, 14, AcidBlood);
        for (int i = 0; i < 6; i++)
            AddBit(BitKind.Smoke, at.X, at.Y, (R() - 0.5f), -0.8f - R(), 3, 24, new SKColor(190, 220, 150, 110));
        Hurt(_alien, _pred, at, _alien.Dir, heavy: false);
        yield return 3;
        _alien.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> SpearThrust()
    {
        yield return Run(CloseIn(_pred, 104));
        _pred.Pose = Pose.Guard;
        yield return 3;
        _pred.Pose = Pose.Thrust;
        for (int i = 0; i < 3; i++) { Shove(_pred, 8 * _pred.Dir); yield return 1; }
        var tip = new SKPoint(_pred.X + _pred.Dir * 66, -46);
        Hurt(_pred, _alien, tip, _pred.Dir, heavy: true);
        yield return 3;
        Shove(_pred, -10 * _pred.Dir);
        yield return 3;
        _pred.Pose = Pose.Walk;
        yield return _rng.Next(3, 9);
    }

    private IEnumerator<Step> PlasmaBolt()
    {
        yield return Run(OpenUp(_pred, 150));
        Face();
        _pred.Pose = Pose.Guard;
        _pred.Cannon = true;
        _audio.Play("lock");
        _sight = _tick;
        yield return 11;
        _sight = -1;
        _audio.Play("laser");
        bool dodge = _rng.Next(3) == 0;
        var m = _pred.CannonPos;
        AddFx(FxKind.Flash, m, 1);
        var chest = _alien.ChestPos;
        const float speed = 17;
        float t = Math.Max(1, Math.Abs(chest.X - m.X) / speed);
        var bolt = Fire1(ShotKind.Plasma, m, speed * _pred.Dir, (chest.Y - m.Y) / t, 0);
        _pred.Lean = -6 * _pred.Dir;
        int n = 0, flight = (int)t;
        while (n++ < flight || (dodge && Math.Abs(bolt.X - Center) < StageLimit + 90))
        {
            if (dodge)
            {
                _alien.Pose = Pose.Attack1;
                _alien.Y = 52 * MathF.Sin(MathF.PI * Math.Min(1, n / (float)(flight + 6)));
            }
            yield return 1;
        }
        _shots.Remove(bolt);
        _pred.Cannon = false;
        if (dodge)
        {
            _alien.Y = 0;
            AddFx(FxKind.Dust, new(_alien.X, -2), 1);
        }
        else
        {
            var at = new SKPoint(bolt.X, bolt.Y);
            Explode(at, 26);
            _audio.Play("explode");
            Hurt(_pred, _alien, at, _pred.Dir, heavy: true);
        }
        yield return 4;
        _pred.Pose = _alien.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> SmartDisc()
    {
        yield return Run(OpenUp(_pred, 125));
        Face();
        _pred.Pose = Pose.Attack1; yield return 3;
        _pred.Pose = Pose.Attack2; yield return 2;
        _pred.Pose = Pose.Attack3;
        int dir = _pred.Dir;
        var disc = Fire1(ShotKind.Disc, new(_pred.X + 60 * dir, -62), 14 * dir, 0, 0);
        _audio.Play("charge");
        // out, through, and back again
        bool hitOut = false, hitBack = false;
        float reach = _alien.X + dir * 70;
        for (int i = 0; i < 40; i++)
        {
            bool returning = disc.Vx * dir < 0;
            if (!returning && (disc.X - reach) * dir > 0) { disc.Vx = -15 * dir; disc.Vy = 0.6f; }
            if (!hitOut && (disc.X - _alien.X) * dir > 0)
            {
                hitOut = true;
                Hurt(_pred, _alien, new(_alien.X, disc.Y), dir, heavy: false, knock: 2);
            }
            if (returning && hitOut && !hitBack && (disc.X - _alien.X) * dir < 0)
            {
                hitBack = true;
                Hurt(_pred, _alien, new(_alien.X, disc.Y), -dir, heavy: true, knock: 3);
            }
            if (i == 6) _pred.Pose = Pose.Guard;
            if (returning && (disc.X - _pred.X) * dir < 24) break;
            yield return 1;
        }
        _shots.Remove(disc);
        _pred.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private IEnumerator<Step> CloakAmbush()
    {
        yield return Run(OpenUp(_pred, 100));
        _pred.CloakTarget = 1;
        _audio.Play("charge");
        yield return 9;
        // slip past while the alien searches the air
        float to = _alien.X + _pred.Dir * SwingReach;
        if (Math.Abs(to - Center) > StageLimit) to = _alien.X - _pred.Dir * SwingReach;
        Glide(_pred, to, 6.5f);
        for (int i = 0; i < 34 && Math.Abs(_pred.X - _pred.TargetX) > 1; i++)
        {
            if (i % 9 == 4) _alien.Dir = -_alien.Dir;
            yield return 1;
        }
        _pred.Dir = _pred.X < _alien.X ? 1 : -1;
        _alien.Dir = _pred.Dir;             // looking the wrong way
        yield return 4;
        _pred.CloakTarget = 0;
        _pred.Pose = Pose.Attack1; yield return 4;
        _pred.Pose = Pose.Attack2; yield return 2;
        _pred.Pose = Pose.Attack3;
        Strike(_pred, _alien, heavy: true, canGuard: false);
        yield return 5;
        Face();
        _pred.Pose = Pose.Walk;
        yield return _rng.Next(4, 10);
    }

    private Shot Fire1(ShotKind kind, SKPoint at, float vx, float vy, float gravity)
    {
        var s = new Shot { Kind = kind, X = at.X, Y = at.Y, PrevX = at.X, PrevY = at.Y, Vx = vx, Vy = vy, Gravity = gravity };
        _shots.Add(s);
        return s;
    }

    // ---------- hits ----------

    /// <summary>A melee blow; sometimes parried.</summary>
    private void Strike(Fighter a, Fighter v, bool heavy, bool canGuard = true)
    {
        var at = new SKPoint(v.X - a.Dir * 14, -v.Y - v.Frame.H * (0.5f + R() * 0.2f));
        if (canGuard && _rng.Next(7) == 0)
        {
            v.Pose = Pose.Guard;
            Sparks(at, 18);
            AddFx(FxKind.Star, at, a.Dir);
            _audio.Play("hit2");
            Shove(v, 4 * a.Dir);
            Shake(1.5f);
            return;
        }
        Hurt(a, v, at, a.Dir, heavy);
    }

    private void Hurt(Fighter a, Fighter v, SKPoint at, int dir, bool heavy, float? knock = null)
    {
        v.Pose = Pose.Walk;
        v.CloakTarget = 0;
        v.Flash = heavy ? 5 : 3;
        v.Lean = (heavy ? 16 : 9) * dir;
        Shove(v, (knock ?? (heavy ? 9 : 4)) * dir);
        Splatter(at, heavy ? _rng.Next(22, 36) : _rng.Next(10, 18), dir, v.Blood);
        AddFx(FxKind.Star, at, dir);
        if (heavy) AddFx(FxKind.Ring, at, dir);
        AddFx(FxKind.Dust, new(v.X, -2), dir);
        _audio.Play(_rng.Next(3) switch
        {
            0 => v == _alien ? "pain_alien" : "pain_pred",
            1 => "hit1",
            _ => "hit2",
        });
        Shake(heavy ? 2.5f : 1.2f);
        Damage(v);

        _combo = _comboBy == a && _tick - _lastHitTick < 14 ? _combo + 1 : 1;
        _comboBy = a;
        _lastHitTick = _tick;
    }

    private void Impact(Fighter a, Fighter v, bool heavy) =>
        Splatter(v.ChestPos, heavy ? 40 : 16, a.Dir, v.Blood);

    /// <summary>
    /// The result is already decided; health follows a script so the bars
    /// tell a story: the eventual loser leads until late, then collapses.
    /// </summary>
    private void Damage(Fighter v)
    {
        if (_roundLoser == null) return;
        float p = Math.Clamp((_tick - _roundStart + 12f) / Math.Max(1, _roundEnd - _roundStart), 0, 1);
        float curve = v == _roundLoser
            ? p < 0.6f ? 1 - 0.38f * (p / 0.6f) : 0.62f - 0.57f * ((p - 0.6f) / 0.4f)
            : p < 0.6f ? 1 - (0.9f - _roundWinnerHp) * (p / 0.6f)
                       : _roundWinnerHp + 0.1f - 0.1f * ((p - 0.6f) / 0.4f);
        v.Hp = Math.Max(0.03f, Math.Min(v.Hp - 0.004f, curve));
    }

    // ---------- the end ----------

    private IEnumerator<Step> Finisher()
    {
        _shots.Clear();
        _sight = -1;
        _roundLoser = null;
        foreach (var f in _both)
        {
            f.Pose = Pose.Walk; f.Y = 0; f.CloakTarget = 0; f.Cannon = false; f.HoldLean = false;
            f.HaltHere();
        }
        Face();
        _loser.Hp = Math.Min(_loser.Hp, 0.04f);
        _winner.Hp = Math.Max(_winner.Hp, 0.1f);
        Say("FINISH IT!", 22, Red, DarkRed, 4.5f);
        // the loser sways, dazed
        for (int i = 0; i < 20; i++) { _loser.Lean = 6 * MathF.Sin(i * 0.5f); yield return 1; }

        bool classic = _rng.Next(2) == 0;
        yield return Run(_winner == _alien
            ? classic ? Headbite() : TailImpale()
            : classic ? ShoulderLaser() : Beheading());

        _loser.Hp = 0;
        _winner.RoundsWon++;
        // hold the pose over the body while the blood spreads
        for (int i = 0; i < 7; i++)
        {
            Splatter(new(_loser.X + (R() - 0.5f) * 60, -4), 4, _rng.Next(2) * 2 - 1, _loser.Blood);
            AddStain(_loser.X + (R() - 0.5f) * 70, 16, _loser.Blood);
            yield return 4;
        }
    }

    private void Kill(Fighter v, int dir)
    {
        v.Lean = v.PrevLean = 0;
        v.HoldLean = false;
        v.Y = 0;
        v.Pose = Pose.Dead;
        AddFx(FxKind.Dust, new(v.X, -2), dir);
        AddFx(FxKind.Dust, new(v.X, -2), -dir);
        Shake(3);
    }

    private IEnumerator<Step> Headbite()
    {
        yield return Run(CloseIn(_alien, 46, 3.4f));
        _alien.Pose = Pose.Attack3;
        _alien.HoldLean = _pred.HoldLean = true;
        _pred.Lean = 0;
        for (int i = 1; i <= 6; i++) { _alien.Lean = -_alien.Dir * i * 2f; yield return 1; }
        for (int i = 1; i <= 4; i++) { _jaw = i / 4f; yield return 1; }
        var head = _pred.HeadPos;
        _pred.Flash = 8;
        Splatter(head, 60, _alien.Dir, _pred.Blood);
        AddFx(FxKind.BigStar, head, _alien.Dir);
        AddFx(FxKind.Ring, head, _alien.Dir);
        _audio.Play("bite");
        Shake(4, 6);
        for (int i = 0; i < 5; i++) { Splatter(head, 7, _alien.Dir, _pred.Blood); yield return 3; }
        _audio.Play("death_pred");
        for (int i = 5; i >= 0; i--) { _jaw = i / 6f; yield return 1; }
        _jaw = 0;
        _alien.HoldLean = false;
        Kill(_pred, _alien.Dir);
    }

    private IEnumerator<Step> TailImpale()
    {
        yield return Run(CloseIn(_alien, 78, 4));
        int toward = _alien.Dir;
        _alien.Dir = -toward;
        _alien.HoldLean = _pred.HoldLean = true;
        _pred.Lean = 0;
        for (int i = 1; i <= 5; i++) { _alien.Lean = -4 * i * toward; yield return 1; }   // tail up
        for (int i = 0; i < 2; i++) { Shove(_alien, 10 * toward); yield return 1; }
        _pred.Flash = 8;
        var chest = _pred.ChestPos;
        Splatter(chest, 60, toward, _pred.Blood);
        AddFx(FxKind.BigStar, chest, toward);
        _audio.Play("bite");
        Shake(4, 6);
        // hoisted on the tail...
        for (int i = 1; i <= 10; i++)
        {
            _pred.Y = 26 * MathF.Sin(MathF.PI / 2 * i / 10);
            _pred.Lean = 1.6f * i * toward;
            _alien.Lean = -(20 + i) * toward;
            if (i % 3 == 0) Splatter(_pred.ChestPos, 5, toward, _pred.Blood);
            yield return 1;
        }
        _audio.Play("death_pred");
        yield return 8;
        // ...and slammed down
        for (int i = 1; i <= 4; i++)
        {
            _pred.Y = 26 * (1 - i / 4f);
            _pred.Lean = (16 + 14 * i) * toward;
            _alien.Lean = -(30 - 7 * i) * toward;
            Shove(_pred, 4 * toward);
            yield return 1;
        }
        _alien.HoldLean = false;
        Kill(_pred, toward);
        Splatter(new(_pred.X, -6), 30, toward, _pred.Blood);
        yield return 6;
        _alien.Dir = toward;
    }

    private IEnumerator<Step> ShoulderLaser()
    {
        yield return Run(OpenUp(_pred, 140));
        Face();
        _pred.Pose = Pose.Guard;
        _pred.Cannon = true;
        _audio.Play("lock");
        _sight = _tick;
        yield return 13;
        _audio.Play("charge");
        yield return 7;
        _sight = -1;
        _beam = _tick;
        _audio.Play("laser");
        _alien.HoldLean = true;
        yield return 3;
        var head = _alien.HeadPos;
        Explode(head, 60);
        Splatter(head, 44, _pred.Dir, _alien.Blood);
        AddFx(FxKind.BigStar, head, _pred.Dir);
        _audio.Play("explode");
        Shake(5, 9);
        _alien.Flash = 6;
        yield return 5;
        _beam = -1;
        _alien.HoldLean = false;
        _audio.Play("death_alien");
        Kill(_alien, _pred.Dir);
        yield return 6;
        _pred.Cannon = false;
    }

    private IEnumerator<Step> Beheading()
    {
        yield return Run(OpenUp(_pred, 130));
        Face();
        int dir = _pred.Dir;
        _pred.Pose = Pose.Attack1; yield return 5;
        _pred.Pose = Pose.Attack2; yield return 3;
        _pred.Pose = Pose.Attack3;
        _audio.Play("charge");
        var disc = Fire1(ShotKind.Disc, new(_pred.X + 60 * dir, -62), 15 * dir, 0, 0);
        while ((disc.X - _alien.X) * dir < 0) yield return 1;
        var head = _alien.HeadPos;
        _alien.Flash = 8;
        _alien.HoldLean = true;
        Splatter(head, 80, dir, _alien.Blood);
        Splatter(head, 30, -dir, _alien.Blood);
        AddFx(FxKind.BigStar, head, dir);
        AddFx(FxKind.Ring, head, dir);
        _audio.Play("hit1");
        Shake(4, 6);
        yield return 4;
        disc.Vx = -15 * dir;
        // a beat of silence, then it topples
        for (int i = 1; i <= 7; i++) { _alien.Lean = i * i * 0.9f * dir; yield return 1; }
        _audio.Play("death_alien");
        Kill(_alien, dir);
        for (int i = 0; i < 20 && (disc.X - _pred.X) * dir > 24; i++) yield return 1;
        _shots.Remove(disc);
    }

    private IEnumerator<Step> Victory()
    {
        _winner.Pose = Pose.Raise;
        _audio.Play(_winner == _pred ? "roar_pred" : "roar_alien");
        bool a = _winner == _alien;
        int aw = _opt.AlienWins + (a ? 1 : 0), pw = _opt.PredatorWins + (a ? 0 : 1);
        Say(a ? "ALIEN WINS" : "PREDATOR WINS", 60, a ? AlienTop : PredTop, a ? AlienBottom : PredBottom, 4,
            $"ALIEN {aw} - {pw} PREDATOR");
        for (int i = 0; i < 22; i++)
        {
            _winner.X += i % 2 == 0 ? 1.2f : -1.2f;     // roaring shudder
            _winner.HaltHere();
            yield return 1;
        }
        yield return 6;
        _hud = false;
    }

    private IEnumerator<Step> DragOff(float exitDist)
    {
        int dir = _winner == _alien ? -1 : 1;
        var w = _winner;
        var l = _loser;
        w.Pose = Pose.Walk;
        w.Dir = -dir;

        // step past the body so it trails behind
        float hook = w == _alien ? 92 : 66;
        w.Dir = SignOr(l.X + dir * hook - w.X, dir);
        w.Speed = 5;
        w.TargetX = l.X + dir * hook;
        for (int i = 0; i < 40 && Math.Abs(w.X - w.TargetX) > 1; i++) yield return 1;
        w.Dir = dir;
        l.Dir = w == _alien ? dir : -dir;
        w.Pose = Pose.Drag;
        yield return 4;

        // whatever time is left is the time it takes
        float edge = dir > 0 ? _w + hook + 90 : -hook - 90;
        float dist = Math.Abs(edge - w.X), start = w.X;
        float speed = Math.Max(1.15f, dist / Math.Max(1, _deadline - _tick - 4));
        _musicFading = true;
        while ((edge - w.X) * dir > 0)
        {
            w.X += speed * dir;
            w.HaltHere();
            l.X = w.X - dir * hook;
            l.Y = w == _pred && _tick / 4 % 2 == 0 ? 0.8f : 0;      // jostled by his steps
            if (_tick % 7 == 0)
            {
                Splatter(new(l.X, -2), 2, -dir, l.Blood);
                AddStain(l.X - dir * 20, 9, l.Blood);
            }
            _audio.FadeMusic(1 - Math.Clamp(Math.Abs(w.X - start) / dist * 1.1f, 0, 1));
            yield return 1;
        }
    }
}
