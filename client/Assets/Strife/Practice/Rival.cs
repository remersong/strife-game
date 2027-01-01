using System;
using System.Collections.Generic;
using System.Linq;

namespace Strife.Practice
{
    /// Plays for one person, knowing only what someone in that place could see, and
    /// leaving to its teammates what they are already doing.
    public class Rival
    {
        /// What this rival cares about. 1 is ordinary.
        public class Temper { public float Greed = 1, Spite = 1, Cutting = 1, City = 1, Nerve = 1, Houses = 1, Walls = 1, Mills = 1, Mortars = 1, Rails = 1; }

        readonly Battle g;
        readonly int who, team;
        readonly Temper t;
        readonly Random random;
        readonly float[] guess; // remembered strength of each block
        readonly float[] avoid; // until when, after a bad surprise
        int to = -1; // the block being walked to
        float walked, rest, thought, railed = -30;

        /// How often it looks at the game, and for how long, in seconds of battle. In
        /// between it only finishes what it set out to do, like someone who has put the
        /// phone away. 0 is always there.
        public float Every, For;
        float wakes, sleeps;

        /// Where it stands, in meters.
        public float X { get => Me.X; private set => Me.X = value; }
        public float Y { get => Me.Y; private set => Me.Y = value; }

        /// How many troops what used to be one is now.
        float U => g.R.Scale;

        Battle.Commander Me => g.Commanders[who];

        public Rival(Battle game, int who, Temper temper, Random random)
        {
            (g, this.who, team, t, this.random) = (game, who, game.Commanders[who].Team, temper, random);
            guess = game.Blocks.Select(b => b.City ? game.R.City : b.Name != null ? game.R.Landmark : game.R.Neutral).ToArray();
            avoid = new float[guess.Length];
            thought = (float)random.NextDouble() * 1.5f;
        }

        /// What it has in mind, to keep along with the battle.
        [Serializable] public class Mind { public float[] guess, avoid; public int to; public float walked, rest, thought, railed, wakes, sleeps; }

        public Mind Save() => new() { guess = guess.ToArray(), avoid = avoid.ToArray(), to = to, walked = walked, rest = rest, thought = thought, railed = railed, wakes = wakes, sleeps = sleeps };

        public void Load(Mind m)
        {
            m.guess.CopyTo(guess, 0);
            m.avoid.CopyTo(avoid, 0);
            (to, walked, rest, thought, railed, wakes, sleeps) = (m.to, m.walked, m.rest, m.thought, m.railed, m.wakes, m.sleeps);
        }

        public void Tick(float dt)
        {
            if (g.Over) return;
            var away = false;
            if (Every > 0)
            {
                if (g.Time >= wakes) (sleeps, wakes) = (g.Time + For, g.Time + Every * (.6f + .8f * (float)random.NextDouble()));
                away = g.Time > sleeps;
            }
            if ((thought -= dt) < 0 && !away)
            {
                thought = 1.5f;
                Plan();
            }
            if ((rest -= dt) > 0) return;
            var here = g.Blocks[Me.At];
            if (to < 0 || to == here.Id && walked >= 1)
            {
                Watch();
                if (here.Owner != team && here.Home < 0 && Me.Army >= 2)
                {
                    // Nobody heals unclaimed land, so every troop spent there counts.
                    if (here.Owner < 0) return;
                    // In a fight, the truth is plain. Back off from a losing one.
                    if (Me.Army > here.Troops * g.Cost(here) * (1.05f - .1f * t.Nerve)) return;
                    avoid[here.Id] = g.Time + 12;
                }
                if (away) return;
                if (here.Owner == team) Settle(here);
                to = Choose();
                walked = 0;
                if (to < 0)
                {
                    rest = 1;
                    return;
                }
            }
            // The step into the next block happens halfway.
            var from = Me.At == to ? null : here;
            var (a, b) = (new { X, Y }, g.Blocks[to]);
            var left = (float)Math.Sqrt((b.X - X) * (b.X - X) + (b.Y - Y) * (b.Y - Y));
            var step = g.R.Speed * dt;
            if (left <= step) (X, Y, walked) = (b.X, b.Y, 1);
            else (X, Y) = (a.X + (b.X - a.X) * step / left, a.Y + (b.Y - a.Y) * step / left);
            if (from != null && Battle.Distance(from, b) / 2 >= left)
            {
                if (g.Walled(b, team))
                {
                    // Walls went up on the way there.
                    (to, walked, X, Y) = (from.Id, 0, X - (b.X - X) * .1f, Y - (b.Y - Y) * .1f);
                    return;
                }
                Me.Gather = Strips(b, Me.Army);
                var goal = Me.Goal;
                g.Enter(who, to);
                Me.Goal = goal;
            }
        }

        /// Whether to collect the troops of its own land, or leave it guarded.
        bool Strips(Battle.Block b, float army) => !b.City && (army < 40 * U || !b.Next.Any(n => Rivals(g.Blocks[n])));

        /// Cutting a city off from home is as good as an attack on it.
        static float Worth((int blocks, bool city) cut) => Math.Min(cut.blocks, 12) + (cut.city ? 16 : 0);

        bool Rivals(Battle.Block b) => b.Owner >= 0 && b.Owner != team;

        void Watch()
        {
            foreach (var b in g.Blocks)
            {
                if (b.Owner == team) continue;
                var known = g.Sees(team, b) ? b.Troops : -1f;
                if (b.City && b.Owner < 0) known = g.R.City; // everyone knows how it starts
                if (known >= 0) guess[b.Id] = known;
                else if (Rivals(b)) guess[b.Id] = Math.Min(40 * U, guess[b.Id] + .3f * U);
            }
        }

        /// Decides what to leave behind on arriving in its own land.
        void Settle(Battle.Block b)
        {
            if (b.Rails.Count > 0) Fetch(b);
            if (b.City && b.Troops < 80 * U && Me.Army > 15 * U) g.Drop(who, g.Left < 120 ? .9f : .75f);
            var key = b.Home < 0 && b.Next.Any(n => Rivals(g.Blocks[n])) ? Worth(g.Behind(team, b.Id)) : 0;
            if (key < 4 || b.Troops > 15 * U || b.Walls > 0) return;
            if (Me.Army > 30 * U) g.Drop(who, .3f);
        }

        bool Exposed(Battle.Block b) => b.Next.Any(n => Rivals(g.Blocks[n]));

        /// Spends what the team has, or saves up for something better.
        void Plan()
        {
            var wishes = new List<(float worth, Battle.Kind kind, Battle.Block at)>();
            void Wish(float worth, Battle.Kind kind, Battle.Block at)
            {
                if (worth > 0 && g.Hinders(team, at, kind) == null) wishes.Add((worth, kind, at));
            }
            var own = g.Blocks.Where(b => b.Owner == team && b.Linked).ToArray();
            var houses = own.Sum(b => b.Built.Count(k => k == Battle.Kind.House));
            foreach (var b in own)
            {
                var exposed = Exposed(b);
                if (g.Left > 330) Wish(3.4f * t.Mills * (exposed ? .5f : 1), Battle.Kind.Mill, b);
                if (g.Left > 100) Wish(3 * t.Houses * (exposed ? .6f : 1) * (b.Makes >= 0 ? .8f : 1) / (1 + houses * .12f), Battle.Kind.House, b);
                if (b.City) Wish(9 * t.Walls, Battle.Kind.Walls, b);
                else if (exposed) Wish(t.Walls * (.35f * Worth(g.Behind(team, b.Id)) + 1.1f * b.Built.Count), Battle.Kind.Walls, b);
            }
            foreach (var goal in g.Blocks.Where(b => b.Owner >= 0 && g.Walled(b, team)))
            {
                var near = g.Around(goal.Id, g.R.MortarReach).Select(i => g.Blocks[i]).Where(b => b.Owner == team && b.Linked).ToArray();
                if (near.Any(b => b.Built.Contains(Battle.Kind.Mortar))) continue;
                foreach (var b in near) Wish(t.Mortars * (goal.City ? 11 : .4f * Worth(g.Behind(goal.Owner, goal.Id))) * (Exposed(b) ? .8f : 1), Battle.Kind.Mortar, b);
            }
            // Things are built where one stands. What is wanted elsewhere waits for a visit.
            var reach = wishes.Where(w => w.at.Id == Me.At).ToList();
            wishes = reach;
            if (wishes.Count == 0)
            {
                Join();
                return;
            }
            var top = wishes.OrderByDescending(w => w.worth).First();
            var price = g.Price(top.kind, top.at);
            if (g.Build(team, top.at, top.kind)) return;
            // Meanwhile, spend only what the best plan is not waiting for.
            foreach (var w in wishes.OrderByDescending(w => w.worth).Where(w => w.worth > top.worth * .3f))
            {
                var other = g.Price(w.kind, w.at);
                if (Enumerable.Range(0, 4).All(k => other[k] == 0 || g.Stock[team][k] - other[k] >= price[k]) && g.Build(team, w.at, w.kind)) return;
            }
            if (top.worth <= 8) Join();
        }

        /// Runs a rail home from the front, to fetch troops without walking back.
        void Join()
        {
            var here = g.Blocks[Me.At];
            if (g.Time - railed < 45 / t.Rails || here.Owner != team || here.Rails.Count > 0 || !Exposed(here)) return;
            var way = g.Route(team, here.Id, g.Blocks.First(b => b.Home == team).Id);
            if (way != null && way.Count > 2 && way.Count < 8 && g.LayRail(team, way)) railed = g.Time;
        }

        /// Brings troops over from the other stops.
        void Fetch(Battle.Block here)
        {
            foreach (var b in g.Stops(here.Id).Select(i => g.Blocks[i]).Where(b => !b.City).OrderByDescending(b => b.Troops))
            {
                var n = (int)Math.Min(b.Troops - (Exposed(b) ? 15 * U : g.R.Keep), g.R.ArmyMost * .8f - Me.Army);
                if (n >= 5 * U) g.Move(who, n, b.Id);
            }
        }

        /// Finds the most worthwhile trip, and returns its first step.
        int Choose()
        {
            int n = g.Blocks.Length, at = Me.At;
            var time = Enumerable.Repeat(float.MaxValue, n).ToArray();
            var army = new float[n];
            var worth = new float[n];
            var first = Enumerable.Repeat(-1, n).ToArray();
            var open = new HashSet<int> { at };
            var done = new bool[n];
            (time[at], army[at]) = (0, Me.Army);
            var best = (score: 0f, step: -1, goal: -1);
            var friends = g.Commanders.Where(c => c != Me && c.Team == team).ToArray();
            var cityCut = g.Blocks[g.CityId].Owner == team && !g.Blocks[g.CityId].Linked;
            while (open.Count > 0)
            {
                var i = -1;
                foreach (var k in open) if (i < 0 || time[k] < time[i]) i = k;
                open.Remove(i);
                done[i] = true;
                if (i != at)
                {
                    var score = worth[i] / (time[i] + 5) * (.85f + .3f * (float)random.NextDouble());
                    if (score > best.score) best = (score, first[i], i);
                }
                foreach (var k in g.Blocks[i].Next)
                {
                    if (done[k]) continue;
                    var b = g.Blocks[k];
                    var when = time[i] + Battle.Distance(g.Blocks[i], b) / g.R.Speed;
                    float left = army[i], value = worth[i] * .92f;
                    if (b.Owner == team)
                    {
                        var got = Strips(b, left) ? Math.Max(0, Math.Min(b.Troops - g.R.Keep, g.R.ArmyMost - left)) : 0;
                        left += got;
                        value += got * .13f / U;
                        // Rescue land under attack, and stand by the city at the end.
                        if (g.Fighting(b)) value += (b.City ? 40 : 3) * (left > 10 * U ? 1 : 0);
                        if (b.City && g.Left < 110) value += left > 20 * U ? 25 : 0;
                    }
                    else if (b.Home >= 0 || g.Walled(b, team)) continue;
                    else
                    {
                        if (g.Time < avoid[k]) continue;
                        var cost = guess[k] * g.Cost(b);
                        var need = cost * (b.City ? 1.15f : 1.1f) / t.Nerve + g.R.Keep;
                        if (left < 1)
                        {
                            // Without troops, it can slip through anyone's land, but only to get home.
                            if (when < time[k])
                            {
                                (time[k], army[k], worth[k], first[k]) = (when, 0, value, i == at ? k : first[i]);
                                open.Add(k);
                            }
                            continue;
                        }
                        if (left < need)
                        {
                            // Too few to take it. On unclaimed land they still bring it nearer.
                            if (b.Owner >= 0 || left < 5 * U) continue;
                            when += left / g.R.Fight;
                            value += (b.City ? 45 * t.City : 2) * .7f * left / need;
                            if (when >= time[k]) continue;
                            (time[k], army[k], worth[k], first[k]) = (when, 0, value, i == at ? k : first[i]);
                            open.Add(k);
                            continue;
                        }
                        when += cost / g.R.Fight;
                        left -= cost + g.R.Keep;
                        if (b.City) value += 45 * t.City * (g.Left < 200 ? 2 : 1);
                        else
                        {
                            value += b.Name != null ? 3.2f : 1.5f * t.Greed;
                            if (b.Makes >= 0) value += 1.2f + .3f / (.08f + g.Income(team, b.Makes));
                            if (Rivals(b)) value += b.Built.Count * .8f;
                            // Mend the road to its own city first of all.
                            if (cityCut && b.Next.Any(x => g.Blocks[x].Owner == team && g.Blocks[x].Linked)) value += 6 * t.City;
                            // One is enough for most land.
                            if (friends.Any(f => f.Goal == k || f.At == k)) value -= .8f;
                            if (Rivals(b)) value += t.Spite * .8f + t.Cutting * .9f * Worth(g.Behind(b.Owner, k));
                        }
                    }
                    if (when >= time[k]) continue;
                    (time[k], army[k], worth[k], first[k]) = (when, left, value, i == at ? k : first[i]);
                    open.Add(k);
                }
            }
            Me.Goal = best.goal;
            return best.step;
        }
    }
}
