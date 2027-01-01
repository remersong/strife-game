using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Strife.Practice;

/// Plays practice battles without the app, to check and tune the rules.
/// See rounds.sh.
static class Rounds
{
    /// Ways to play. One team gets the first temper, the other the second.
    static readonly Dictionary<string, (Rival.Temper one, Rival.Temper others)> Ways = new()
    {
        ["same"] = (new(), new()),
        ["nothing"] = (new() { Houses = 0, Walls = 0, Mills = 0, Mortars = 0, Rails = .001f }, new()),
        ["houses"] = (new() { Houses = 3 }, new()),
        ["walls"] = (new() { Walls = 3 }, new()),
        ["mills"] = (new() { Mills = 3 }, new()),
        ["no walls"] = (new() { Walls = 0 }, new()),
        ["no mortar"] = (new() { Mortars = 0 }, new()),
        ["cuts"] = (new() { Cutting = 1.6f }, new() { Cutting = 0 }),
        ["always on"] = (new(), new()), // one team never puts the phone away
        ["twice"] = (new(), new()), // one team plays twice as often
    };

    static Battle.Block[] Load(string path)
    {
        var found = Regex.Matches(File.ReadAllText(path), "\\{(?:\"name\":\"([^\"]*)\",)?(\"city\":true,)?\"lat\":([-0-9.]+),\"lng\":([-0-9.]+),\"ring\":\\[[^\\]]*\\],\"next\":\\[([^\\]]*)\\]\\}");
        return found.Cast<Match>().Select((m, i) => new Battle.Block
        {
            Id = i, Name = m.Groups[1].Success ? m.Groups[1].Value : null, City = m.Groups[2].Success,
            Y = (float)(double.Parse(m.Groups[3].Value) * 110574 % 100000), X = (float)(double.Parse(m.Groups[4].Value) * 92200 % 100000),
            Next = m.Groups[5].Value.Split(',').Select(int.Parse).ToArray(),
        }).ToArray();
    }

    /// One number, or several with commas between them.
    static object Value(string s) => s.Contains(',') ? s.Split(',').Select(float.Parse).ToArray() : (object)float.Parse(s);

    static int Main(string[] args)
    {
        if (args[1] == "check") return Check(args[0]);
        var n = int.Parse(args[1]);
        var (one, others) = Ways[args[2]];
        var rules = Battle.Rules.HalfDay();
        var each = 2; // players on a team
        var seed = 9000;
        float every = 60, stay = 8; // how often they look, and for how long, in seconds of battle
        foreach (var set in args.Skip(3).Select(x => x.Split('=')))
        {
            if (set[0] == "Seed") { seed = int.Parse(set[1]); continue; }
            if (set[0] == "Each") { each = int.Parse(set[1]); continue; }
            if (set[0] == "Every") { every = float.Parse(set[1]); continue; }
            if (set[0] == "For") { stay = float.Parse(set[1]); continue; }
            var rule = typeof(Battle.Rules).GetField(set[0]);
            rule.SetValue(rules, rule.FieldType == typeof(int) ? int.Parse(set[1]) : Value(set[1]));
        }
        var built = new int[5];
        var breached = 0;
        var armies = new List<float>();
        var firsts = new List<float>();
        var unspent = new float[4];
        float took = 0, early = 0, late = 0, empty = 0, looks = 0, stolen = 0, neutral = 0, taken = 0, margin = 0;
        var meets = new List<float>(); // when the two teams first have neighboring land
        float wins = 0;
        int flips = 0, steady = 0, held = 0;
        for (var s = 0; s < n; s++)
        {
            var random = new Random(s + seed);
            var g = new Battle(rules, Load(args[0]), 2, each, random);
            var rivals = Enumerable.Range(0, 2 * each).Select(i =>
            {
                var chosen = i / each == s % 2;
                return new Rival(g, i, chosen ? one : others, random) { Every = !chosen ? every : args[2] == "always on" ? 0 : args[2] == "twice" ? every / 2 : every, For = stay };
            }).ToArray();
            g.Happened += (news, b, by, was) => { if (news == Battle.News.Withered) neutral++; if (news == Battle.News.Dropped) taken++; if (news == Battle.News.Breached) breached++; };
            g.Happened += (news, b, by, was) => { if (news is not (Battle.News.Took or Battle.News.Lost)) return; took++; if (news == Battle.News.Lost) stolen++; if (g.Time < 75) early++; if (g.Left < 300) late++; };
            var first = new float[2];
            g.Happened += (news, b, by, was) => { if (news == Battle.News.Built && first[by] == 0) first[by] = g.Time; };
            var half = -1;
            var met = rules.Length;
            var led = -1;
            var next = 0f;
            while (!g.Over)
            {
                if (g.Time >= next)
                {
                    next += 10;
                    looks += g.Commanders.Length;
                    if (met == rules.Length && g.Blocks.Any(b => b.Owner == 0 && b.Next.Any(i => g.Blocks[i].Owner == 1))) met = g.Time;
                    if (g.Time > 75 && g.Score(0) != g.Score(1) && led != (led = g.Leader())) flips++;
                    empty += g.Commanders.Count(c => c.Army < rules.Keep);
                    armies.AddRange(g.Commanders.Select(c => c.Army));
                }
                foreach (var r in rivals) r.Tick(.05f);
                g.Tick(.05f);
                if (half < 0 && g.Left < rules.Length / 2) half = g.Leader();
            }
            meets.Add(met);
            margin += (float)Math.Max(g.Score(0), g.Score(1)) / Math.Max(1, Math.Min(g.Score(0), g.Score(1))) / n;
            foreach (var b in g.Blocks) foreach (var k in b.Built) built[(int)k]++;
            built[4] += g.Blocks.Sum(b => b.Rails.Count) / 2;
            for (var k = 0; k < 4; k++) unspent[k] += g.Stock.Average(x => x[k]) / n;
            firsts.AddRange(first.Select(t => t == 0 ? rules.Length : t));
            wins += g.Leader() == s % 2 ? 1 : g.Leader() < 0 ? .5f : 0;
            if (g.Leader() == half) steady++;
            held += g.Blocks.Count(b => b.Owner >= 0);
        }
        Console.WriteLine($"{string.Join(" ", args.Skip(2)),-9} wins {100 * wins / n:0}% (even is 50%), {took / n / each / 2:0.0} tiles taken each, {early / n / each / 2:0.0} in the first hour, {late / n / each / 2:0.0} in the last four, {stolen / n:0.0} from each other, teams meet after {meets.Average() / 75:0.0} h ({meets.Max() / 75:0.0} at most), {neutral / n:0.0} turned neutral, {taken / n:0.0} drops, winner has {margin:0.00} times the land, out of troops {100 * empty / looks:0}% of the time, lead changes {(float)flips / n - 1:0.0} times, leader at half time wins {100 * steady / n}%, {held / n} blocks held, {breached / (float)n:0.0} walls broken; standing at the end: houses {built[0] / (float)n:0.0}, walls {built[1] / (float)n:0.0}, mortars {built[2] / (float)n:0.0}, mills {built[3] / (float)n:0.0}, track {built[4] / (float)n:0.0}; armies usually {Mid(.5f):0}, at most {Mid(1):0}; first building after {firsts.Average():0} s; left unspent {string.Join("/", unspent.Select(x => x.ToString("0")))}");
        float Mid(float share) => armies.OrderBy(x => x).ElementAt((int)((armies.Count - 1) * share));
        return 0;
    }

    static int Check(string path)
    {
        var failed = 0;
        void That(bool ok, string what)
        {
            if (!ok) failed++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        }
        Battle New() => new Battle(new Battle.Rules(), Load(path), 2, 1, new Random(1));
        void Run(Battle b, float seconds) { for (var t = 0f; t < seconds; t += .05f) b.Tick(.05f); }

        var g = New();
        var me = g.Commanders[0];
        var home = g.Blocks[me.At];
        var free = g.Blocks[home.Next.First(i => g.Blocks[i].Owner < 0 && !g.Blocks[i].City)];
        var defenders = free.Troops;
        var army = me.Army;
        me.ByHand = true;
        g.Enter(0, free.Id);
        Run(g, 10);
        That(free.Owner < 0 && me.Army == army, "nothing happens on arriving until told to");
        That(g.Attack(0, 1) && g.Attack(0, 1) && free.Troops == defenders - 2 && free.Owner < 0, "every tap beats a defender");
        g.Enter(0, home.Id);
        Run(g, 60);
        g.Enter(0, free.Id);
        That(free.Troops == defenders - 2, "walking off and coming back an age later loses nothing");
        g.Attack(0, 1000);
        That(free.Owner == 0 && free.Linked, "the block is taken with its last defender");
        That(Math.Abs(me.Army - (army - defenders - g.R.Keep)) < .1f, "unclaimed land costs one troop for each defender");

        army = me.Army;
        That(g.Leave(0, .5f) && Math.Abs(me.Army + free.Troops - army - g.R.Keep) < 1.5f, "leaving troops loses none");
        (army, defenders) = (me.Army, free.Troops);
        That(g.Move(0, 5) && me.Army == army + 5 && free.Troops == defenders - 5 && !g.Move(0, 500), "troops can be grabbed, but not more than there are");
        That(!g.Sees(1, free), "far away nobody can tell how strong a block is");

        That(!g.Build(0, free, Battle.Kind.Walls), "nothing is built without the resources");
        for (var k = 0; k < 4; k++) g.Stock[0][k] = 1000;
        That(g.Build(0, free, Battle.Kind.Walls) && g.Stock[0][1] == 1000 - g.Price(Battle.Kind.Walls, free)[1], "building takes its price");
        That(g.Build(0, free, Battle.Kind.House) && g.Hinders(0, free, Battle.Kind.Mortar) != null, "a block fits two buildings");
        var (grew, stood) = (g.Growth(free).grows, g.Stands(free));
        That(g.Build(0, free, Battle.Kind.Walls) && g.Stands(free) == 2 * stood && free.Built.Count == 2 && !g.Build(0, free, Battle.Kind.Walls), "walls can be made better, once");
        That(g.Build(0, free, Battle.Kind.House) && Math.Abs(g.Growth(free).grows - grew - g.R.HouseGrows) < .001f, "so can a house");
        var raider = g.Commanders[1];
        (raider.At, raider.Army, me.At) = (free.Id, 500, home.Id);
        Run(g, 10);
        That(free.Owner == 0 && raider.Army == 500, "walls keep any army out");
        var post = g.Blocks[free.Next.First(i => g.Blocks[i].Owner < 0 && !g.Blocks[i].City)];
        raider.At = Array.FindIndex(g.Blocks, b => b.Home == 1);
        var way = g.Route(0, home.Id, free.Id);
        me.Army = 20;
        That(!g.Move(0, 5, free.Id), "troops elsewhere are out of reach without a rail");
        That(g.LayRail(0, way) && !g.LayRail(0, way), "rail joins two neighbors, once");
        (home.Troops, free.Troops) = (30, 40);
        Run(g, 1);
        That(free.Troops >= 40 && free.Troops < 42, "nothing rides the rail by itself");
        That(g.Move(0, 25, free.Id) && me.Army == 45 && free.Troops < 17, "troops at the other end can be grabbed");
        That(g.Move(0, -10, free.Id) && me.Army == 35 && free.Troops > 25, "and sent back");
        me.At = free.Id;
        That(g.Move(0, 10, home.Id) && me.Army == 45, "the same works from the other end");
        me.At = home.Id;
        (post.Owner, post.Linked, post.Home, post.Troops) = (1, true, 1, 50); // a second home, so that it stays supplied
        for (var k = 0; k < 4; k++) g.Stock[1][k] = 1000;
        That(g.Build(1, post, Battle.Kind.Mortar), "a mortar can go up next to walls");
        Run(g, 1);
        That(post.Aim == free.Id && free.Walls < g.Stands(free), "it fires at the walls");
        Run(g, 180);
        That(free.Walls == 0 && free.Built.Count == 1 && free.Better.Count == 1 && !g.Build(0, free, Battle.Kind.Walls), "walls come down and can't go up again under a mortar, and the house still stands");
        (raider.At, raider.Army) = (free.Id, 500);
        Run(g, 40);
        That(free.Owner == 1 && free.Built.Count == 0 && free.Rails.Count == 0 && home.Rails.Count == 0 && free.Severed, "losing a block destroys everything on it, and cuts its rail");
        var deals = Enumerable.Range(0, 30).Select(i => new Battle(new Battle.Rules(), Load(path), 2, 2, new Random(i))).ToArray();
        That(deals.All(d => d.Blocks.Where(b => b.Makes >= 0).GroupBy(b => b.Makes).Select(x => x.Count()).ToArray() is var n && n.Length == 4 && n.Min() == d.R.ScarceSites && n.Max() == d.R.Sites), "all four resources are dealt, one of them scarce");
        That(deals.All(d => d.Blocks.All(b => b.Makes < 0 || b.Name == null && b.Home < 0 && !b.City) && d.Blocks.Count(b => b.Makes < 0) > 40), "most land makes nothing, and towers never do");
        var close = deals.SelectMany(d => d.Commanders.Select(c => d.Around(c.At, 3).Count(i => d.Blocks[i].Makes >= 0))).ToArray();
        That(close.Min() >= 4, $"every home has resources near it: {close.Min()} to {close.Max()} within three tiles");
        var plain = g.Blocks.First(b => b.Makes < 0 && b.Name == null && b.Home < 0 && !b.City);
        (plain.Owner, plain.Linked) = (0, true);
        That(!g.Build(0, plain, Battle.Kind.Mill), "a mill needs a resource");

        g = New();
        me = g.Commanders[0];
        home = g.Blocks[me.At];
        free = g.Blocks[home.Next.First(i => g.Blocks[i].Owner < 0 && !g.Blocks[i].City)];
        (free.Owner, free.Linked, free.Troops) = (0, true, 20);
        var foe = g.Commanders[1];
        (foe.Army, foe.At) = (30, free.Id);
        Run(g, 10);
        That(foe.Army < 2 && free.Owner == 0, "30 troops cannot take 20 on connected land");
        (free.Linked, free.Troops, foe.Army) = (false, 20, 30);
        Run(g, 8);
        That(free.Owner == 1, "30 troops take 20 on land that is cut off");
        That(g.Blocks[free.Id].Linked == false, "the taker's land is cut off too, far from its home");
        foe.At = Array.FindIndex(g.Blocks, b => b.Home == 1);
        foe.Army = 0;
        (free.Owner, free.Troops, free.CutAt) = (0, 10, -1);
        (g.Commanders[0].At, g.Commanders[0].ByHand) = (free.Id, true);
        Run(g, 20);
        That(free.Owner == 0 && free.Troops > 12 && !g.Move(0, 5) && g.Gift(0, free) == 0, "land cut off goes on raising troops, but gives none out");
        That(g.Move(0, -5), "though some can be left there");
        var bridge = (free.Linked = true) && g.Move(0, 5);
        That(bridge, "joined again, they can be taken");
        free.Linked = false;
        var troops = free.Troops;
        Run(g, 50);
        That(free.Owner == -1 && free.Troops >= troops, "cut off for long it is nobody's, and its troops defend it");
        foe.Army = 50;
        foe.At = home.Id;
        Run(g, 10);
        That(home.Owner == 0 && foe.Army == 50, "homes cannot be taken");
        var tower = g.Blocks.First(b => b.Landmark);
        var score = g.Score(0);
        tower.Owner = 0;
        That(g.Score(0) == score + 3 && g.Leader() == 0, "the most land wins, and a landmark counts for three");
        g.Blocks.First(b => b.Landmark && b.Owner < 0).Owner = 1;
        foreach (var b in g.Blocks.Where(b => b.Owner >= 0 && !b.Landmark && b.Home < 0)) b.Owner = -1;
        That(g.Score(0) == g.Score(1) && g.Leader() < 0, "as much land for both is a draw");
        Run(g, 1000);
        That(g.Over && !g.Leave(0, .5f), "nothing moves once time is up");

        // Two against two.
        g = new Battle(new Battle.Rules(), Load(path), 2, 2, new Random(1));
        foreach (var c in g.Commanders) c.ByHand = true;
        var (a, mate, x, y) = (g.Commanders[0], g.Commanders[1], g.Commanders[2], g.Commanders[3]);
        That(a.Team == 0 && mate.Team == 0 && x.Team == 1 && y.Team == 1 && g.Teams == 2, "four players make two teams");
        var open = g.Blocks.First(b => b.Owner < 0 && b.Name == null && !b.City && !b.Next.Contains(a.At) && !b.Next.Contains(x.At));
        (a.At, mate.At, a.Army, mate.Army) = (open.Id, open.Id, 40, 20);
        Run(g, 5);
        That(a.Army == 40 && mate.Army == 20, "teammates do not fight each other");
        (x.At, x.Army) = (open.Id, 30);
        Run(g, 10);
        That(x.Army == 0 && Math.Abs(a.Army + mate.Army - 30) < .2f && a.Army > mate.Army, "teammates fight together, and share the losses");
        (x.At, x.Army) = (Array.FindIndex(g.Blocks, b => b.Home == 1), 30);
        mate.At = y.At;
        var seen = g.See(0);
        That(seen.people.Skip(1).All(p => p.at == -1 && p.x == 0 && p.y == 0 && p.goal == -1), "nobody is told where anyone else is");
        That(seen.stock.Skip(4).All(k => k == 0) && seen.tiles[x.At].troops == -1, "nor what the other team has");
        That(g.See(2).people[0].team == 0 && g.See(2).tiles[x.At].home == 0, "everybody sees their own team as the first");
        var again = new Battle(g.R, Load(path), g.Save());
        foreach (var b in new[] { g, again }) Run(b, 60);
        That(again.Blocks.Zip(g.Blocks, (p, q) => p.Owner == q.Owner && Math.Abs(p.Troops - q.Troops) < .01f).All(same => same) && again.Stock[1][2] == g.Stock[1][2], "a battle that was kept goes on as it was");
        // A fight over one tile, in real seconds.
        g = new Battle(Battle.Rules.HalfDay(), Load(path), 2, 2, new Random(1));
        foreach (var k in g.Commanders) k.ByHand = true;
        void Live(float seconds) { for (var k = 0f; k < seconds; k += .5f) g.Tick(.5f / g.R.Pace); }
        var spot = g.Blocks.First(b => b.Owner < 0 && b.Name == null && !b.City);
        (spot.Owner, spot.Linked, spot.Troops) = (1, true, 100);
        var (raid, guard, help) = (g.Commanders[0], g.Commanders[2], g.Commanders[3]);
        (raid.At, raid.Army, guard.At, guard.Army) = (spot.Id, 300, spot.Id, 150);
        That(!g.Attack(0, g.R.Hit), "a tile with an army on it can't be attacked before that is beaten");
        Live(10);
        That(Math.Abs(raid.Army - 250) < 4 && Math.Abs(guard.Army - 100) < 4, "a fight is live: both sides lose five troops a second");
        (help.At, help.Army) = (spot.Id, 250);
        Live(60);
        That(raid.Army <= 0 && guard.Army + help.Army > 90 && spot.Owner == 1, "a teammate who shows up turns it around");
        (raid.Army, guard.Army, help.Army) = (500, 0, 0);
        var taps = 0;
        while (g.Attack(0, g.R.Hit)) taps++;
        That(spot.Owner == 0 && taps is > 20 and < 40, $"once they are beaten, the tile falls in {taps} taps");
        var day = Battle.Rules.HalfDay();
        That(day.Length * day.Pace == 12 * 3600 && day.Speed / day.Pace < 1.5f, "a long battle takes twelve hours, at walking speed");
        // Troops dropped at a landmark.
        g = new Battle(Battle.Rules.HalfDay(), Load(path), 2, 2, new Random(1));
        foreach (var k in g.Commanders) k.ByHand = true;
        Run(g, 74);
        var early = g.Drop;
        Run(g, 2);
        var where = g.Drop;
        That(early < 0 && where >= 0 && g.Blocks[where].Landmark && !g.Take(0), "after an hour troops are dropped at a landmark, out of reach from afar");
        (g.Commanders[0].At, g.Commanders[2].At) = (where, where);
        That(!g.Take(0), "not while a rival army stands there");
        g.Commanders[2].At = g.Blocks.First(b => b.Home == 1).Id;
        var had = g.Commanders[0].Army;
        That(g.Take(0) && g.Commanders[0].Army == had + 200 && !g.Take(0) && g.Drop < 0, "the first to get there takes them");
        // Friends: the host picked the homes, even right next to each other.
        var chosen = new[] { spot.Id, spot.Next.First(i => !g.Blocks[i].City) };
        g = new Battle(Battle.Rules.Lasting(3), Load(path), chosen, new[] { 0, 1, 1 }, new Random(2));
        That(chosen.All(h => g.Blocks[h].Makes < 0) && g.Blocks.Count(b => b.Makes >= 0) == 30 && g.Blocks[chosen[1]].Home == 1, "chosen homes make nothing, and resources are dealt around them");
        That(g.Commanders.Select(c => c.Team).SequenceEqual(new[] { 0, 1, 1 }) && g.Commanders.All(c => c.Army == 0) && g.Blocks[chosen[0]].Troops == 1000 && g.Blocks[chosen[1]].Troops == 1000, "one against two starts even, with the troops at home");
        That(g.R.Length * g.R.Pace == 3 * 3600 && g.R.Fight / g.R.Pace == day.Fight / day.Pace, "a short battle is a faster one, but armies fight as ever");
        return failed;
    }
}
