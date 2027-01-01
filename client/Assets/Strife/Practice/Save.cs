using System;
using System.Linq;

namespace Strife.Practice
{
    /// Puts a whole battle into plain fields, to keep it or to send it. Seen by
    /// one player, it leaves out what that player could not know.
    public partial class Battle
    {
        [Serializable] public class Tile
        {
            public int owner = -1, home = -1, makes = -1, aim = -1;
            public int[] built = { }, better = { }, rails = { };
            public float troops, walls, fought, hit, changed, cut = -1; // times are the battle's. Troops are -1 if unknown
            public bool linked, severed;
        }

        [Serializable] public class Person
        {
            public string name;
            public int team, at = -1, goal = -1; // at is -1 if unknown
            public float x, y, army;
            public bool by_hand;
        }

        [Serializable] public class State
        {
            public int rules; // which version it is played by
            public float time;
            public Tile[] tiles;
            public Person[] people;
            public float[] stock; // four for each team
            public int drop = -1;
            public float drop_next;
        }

        /// Changes when a battle kept before can't be played on.
        public const int Version = 3;

        public State Save() => new()
        {
            rules = Version, time = Time, drop = Drop, drop_next = dropNext, stock = Stock.SelectMany(x => x).ToArray(),
            tiles = Blocks.Select(b => new Tile
            {
                owner = b.Owner, home = b.Home, makes = b.Makes, aim = b.Aim, built = b.Built.Select(k => (int)k).ToArray(), better = b.Better.Select(k => (int)k).ToArray(), rails = b.Rails.ToArray(),
                troops = b.Troops, walls = b.Walls, fought = b.FoughtAt, hit = b.HitAt, changed = b.ChangedAt, cut = b.CutAt, linked = b.Linked, severed = b.Severed,
            }).ToArray(),
            people = Commanders.Select(c => new Person { name = c.Name, team = c.Team, at = c.At, goal = c.Goal, x = c.X, y = c.Y, army = c.Army, by_hand = c.ByHand }).ToArray(),
        };

        /// What one player may know. That player comes first, and its team is team 0.
        public State See(int who)
        {
            var (s, me) = (Save(), Commanders[who]);
            int Turn(int team) => team < 0 ? team : (team - me.Team + Teams) % Teams;
            for (var i = 0; i < Blocks.Length; i++)
            {
                if (!SeesAlone(who, Blocks[i]) && Blocks[i].Owner >= 0) s.tiles[i].troops = -1;
                (s.tiles[i].owner, s.tiles[i].home) = (Turn(s.tiles[i].owner), Turn(s.tiles[i].home));
            }
            s.stock = Enumerable.Range(0, Teams * 4).Select(i => i < 4 ? Stock[me.Team][i] : 0).ToArray();
            for (var i = 0; i < s.people.Length; i++)
            {
                var p = s.people[i];
                if (i != who)
                {
                    // Nobody is told where anyone else is, teammates included, except
                    // that they share a block. Even then, not where on it.
                    (p.goal, p.x, p.y) = (-1, 0, 0);
                    if (p.at != me.At)
                    {
                        p.at = -1;
                        if (p.team != me.Team) p.army = 0;
                    }
                }
                p.team = Turn(p.team);
            }
            s.people = s.people.Select((p, i) => (p, i)).OrderBy(x => x.i == who ? -1 : x.p.team * 100 + x.i).Select(x => x.p).ToArray();
            return s;
        }

        /// A battle as it was kept, or as it was sent.
        public Battle(Rules rules, Block[] blocks, State s)
        {
            (R, Blocks) = (rules, blocks);
            CityId = Array.FindIndex(blocks, b => b.City);
            Stock = Enumerable.Range(0, s.stock.Length / 4).Select(_ => new float[4]).ToArray();
            Commanders = s.people.Select(_ => new Commander()).ToArray();
            Load(s);
        }

        public void Load(State s)
        {
            (Time, Drop, dropNext) = (s.time, s.drop, s.drop_next);
            for (var i = 0; i < s.stock.Length; i++) Stock[i / 4][i % 4] = s.stock[i];
            for (var i = 0; i < Blocks.Length; i++)
            {
                var (b, t) = (Blocks[i], s.tiles[i]);
                (b.Owner, b.Home, b.Makes, b.Aim, b.Troops, b.Walls) = (t.owner, t.home, t.makes, t.aim, t.troops, t.walls);
                (b.FoughtAt, b.HitAt, b.ChangedAt, b.CutAt, b.Linked, b.Severed) = (t.fought, t.hit, t.changed, t.cut, t.linked, t.severed);
                b.Built.Clear();
                b.Built.AddRange(t.built.Select(k => (Kind)k));
                b.Better.Clear();
                b.Better.AddRange(t.better.Select(k => (Kind)k));
                b.Rails.Clear();
                b.Rails.AddRange(t.rails);
            }
            for (var i = 0; i < Commanders.Length; i++)
            {
                var (c, p) = (Commanders[i], s.people[i]);
                (c.Name, c.Team, c.At, c.Goal, c.X, c.Y, c.Army, c.ByHand) = (p.name, p.team, p.at, p.goal, p.x, p.y, p.army, p.by_hand);
            }
            stale = false;
        }
    }
}
