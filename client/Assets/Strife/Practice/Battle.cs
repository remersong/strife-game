using System;
using System.Collections.Generic;
using System.Linq;

namespace Strife.Practice
{
    /// The rules of a battle between teams. Everyone leads an army of their own;
    /// land and resources belong to the team. Plain C#: the phone, the match
    /// server and the simulator all run this same code.
    public partial class Battle
    {
        /// All the numbers worth arguing about. Rates are per second of battle.
        public class Rules
        {
            public float Pace = 1; // real seconds for each second of battle
            public float Length = 900, Speed = 28; // seconds, meters a second

            /// The same battle over half a day, where everyone moves at walking speed.
            /// What slows it down is troops. An hour is 75 of these seconds, in which a
            /// home raises 750. Unclaimed land takes 200 with those left to hold it, and 7%
            /// more for each tile a team has taken, so that the biggest team doesn't run
            /// away with it. Teams meet five to six hours in. Armies that meet lose five troops a second in real time.
            public static Rules HalfDay() => Lasting(12);
            /// A shorter one is the same battle, only faster, but for walking and for armies that meet.
            public static Rules Lasting(float hours) => new() { Pace = 4 * hours, Fight = 20 * hours, Speed = 62, Hit = 9, Shelter = 2, Tire = .07f,
                Neutral = 150, Landmark = 500, City = 500, StartArmy = 400, HomeTroops = 200, ArmyMost = 1000, Keep = 50,
                HomeGrows = 10, BlockGrows = .1f, LandmarkGrows = .4f, CityGrows = .4f, HouseGrows = 1,
                BlockCap = 300, LandmarkCap = 1000, HomeCap = 2400, CityCap = 1000, HouseRoom = 300, CutLasts = 100, DropEvery = 75, DropTroops = 200,
                Makes = .14f, HomeMakes = .035f, CityMakes = 0 };

            public int Hit = 1; // troops that go in with each tap
            public float Scale => BlockCap / 25; // how big the numbers are, for the computers' judgement
            public float StartArmy = 40, HomeTroops = 30, ArmyMost = 150;
            public float Neutral = 4, Landmark = 12, City = 110; // unclaimed defenders
            public float BlockGrows = .18f, LandmarkGrows = .3f, HomeGrows = .8f, CityGrows = 1;
            public float BlockCap = 25, LandmarkCap = 60, HomeCap = 150, CityCap = 180;
            public float Fight = 7; // troops each side loses a second
            public float Shelter = 2; // troops it takes to beat one on land connected to its home
            public float Tire; // how much more troops all land takes for each tile a team has besides its home, landmarks counting for more
            public float CutLasts = 60; // how long land stays a team's once cut off from home
            public int LandmarkCounts = 3; // tiles that a landmark counts for in the end
            public float DropEvery, DropTroops; // troops left at a landmark now and then, for whoever gets there first
            public float Better = 1.5f, BetterTimes = 2; // what an upgrade costs, next to the building, and how much more that does; no cost means there are none
            public float Keep = 3; // left behind in each block walked through
            // Building. Some tiles make a resource; everything costs two or three kinds.
            public int Sites = 8, ScarceSites = 6; // tiles that make each kind, and the scarce one
            public float Makes = .2f, HomeMakes = .05f, CityMakes = .1f, MillTimes = 3; // a second; homes and the city make every kind
            public float Start = 45; // of each kind
            public int Slots = 2; // buildings on one block, not counting rail
            public float HouseGrows = .3f, HouseRoom = 35; // for each house
            public float WallStands = 100, TowerWallStands = 150, WallMends = .8f;
            public float MortarHits = 2.2f; // a second
            public int MortarReach = 2; // blocks away
            public float[] House = { 60, 30, 0, 0 }, Walls = { 0, 110, 45, 0 }, TowerWalls = { 0, 220, 90, 0 },
                Mortar = { 30, 0, 60, 50 }, Mill = { 30, 0, 25, 35 }, Rail = { 8, 0, 12, 12 }; // rail is for each block it crosses
        }

        public enum Goods { Wood, Stone, Iron, Power }
        public enum Kind { House, Walls, Mortar, Mill, Rail }

        public class Block
        {
            public int Id, Owner = -1, Home = -1; // teams, or -1
            public int Makes = -1; // one of Goods, or -1. Most land makes nothing; homes and the city make every kind
            public readonly List<Kind> Built = new();
            public readonly List<Kind> Better = new(); // those of them that are upgraded
            public float Walls; // how much is left standing; 0 is none
            public readonly List<int> Rails = new(); // blocks next door it is joined to by rail
            public bool Severed; // losing it last time cut a rail
            public int Aim = -1; // what its mortar is firing at
            public float HitAt = -99;
            public string Name;
            public bool City, Linked;
            public bool Landmark => City || Name != null; // raises more, and counts for more
            public float CutAt = -1; // since when it is cut off from home
            public float X, Y, Troops; // meters
            public int[] Next;
            public float FoughtAt = -99, ChangedAt = -99;
        }

        /// Someone with an army: a player, or a computer in a player's place.
        public class Commander
        {
            public int Team, At;
            public string Name;
            public float X, Y; // meters
            public float Army;
            public int Goal = -1; // the block a computer is on its way to, so its teammates leave it that one
            public bool Gather = true; // picks up troops on the way, unless played by hand
            public bool ByHand; // attacks and moves troops only when told to
        }

        public enum News { Took, Lost, Withered, Beaten, Built, Breached, Dropped }

        public readonly Rules R;
        public readonly Block[] Blocks;
        public readonly Commander[] Commanders;
        public readonly float[][] Stock; // what each team has of each resource
        public int Teams => Stock.Length;
        public readonly int CityId;
        public bool Told; // whether a server says what happens, so nothing is made up here
        public int Drop { get; private set; } = -1; // the landmark where troops lie ready, or -1
        float dropNext;
        public float Time { get; private set; }
        public bool Over => Time >= R.Length;
        public float Left => Math.Max(0, R.Length - Time);
        /// What happened, where, by which team and to which.
        public event Action<News, Block, int, int> Happened = delegate { };
        bool stale = true;

        public Battle(Rules rules, Block[] blocks, int teams, int each, Random random)
            : this(rules, blocks, teams, Enumerable.Range(0, teams * each).Select(i => i / each).ToArray(), null, random) { }

        /// With the homes chosen, and who is on which team. Resources are dealt around
        /// the homes, never on them. Then nobody is home yet, so the first troops wait
        /// there, as many for a smaller team.
        public Battle(Rules rules, Block[] blocks, int[] homes, int[] people, Random random) : this(rules, blocks, homes.Length, people, homes, random)
        {
            var most = people.GroupBy(t => t).Max(t => t.Count());
            foreach (var h in homes) blocks[h].Troops += R.StartArmy * most;
            foreach (var c in Commanders) c.Army = 0;
        }

        Battle(Rules rules, Block[] blocks, int teams, int[] people, int[] homes, Random random)
        {
            (R, Blocks) = (rules, blocks);
            CityId = Array.FindIndex(blocks, b => b.City);
            foreach (var b in blocks) b.Troops = b.City ? R.City : b.Name != null ? R.Landmark : R.Neutral;
            homes ??= Homes(teams, random);
            Stock = homes.Select(_ => Enumerable.Repeat(R.Start, 4).ToArray()).ToArray();
            for (var t = 0; t < teams; t++) (blocks[homes[t]].Owner, blocks[homes[t]].Home, blocks[homes[t]].Troops) = (t, t, R.HomeTroops);
            Commanders = people.Select(team =>
            {
                var h = blocks[homes[team]];
                return new Commander { Team = team, At = h.Id, X = h.X, Y = h.Y, Army = R.StartArmy };
            }).ToArray();
            Deal(homes, random);
            Relink();
        }

        public static float Distance(Block a, Block b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        float[] Walks(int from)
        {
            var far = Enumerable.Repeat(float.MaxValue, Blocks.Length).ToArray();
            far[from] = 0;
            var left = new HashSet<int>(Enumerable.Range(0, Blocks.Length));
            while (left.Count > 0)
            {
                var i = left.OrderBy(k => far[k]).First();
                left.Remove(i);
                foreach (var n in Blocks[i].Next) far[n] = Math.Min(far[n], far[i] + Distance(Blocks[i], Blocks[n]));
            }
            return far;
        }

        /// Homes about equally far from the city, and well apart.
        int[] Homes(int teams, Random random)
        {
            var walks = Blocks.Select(b => Walks(b.Id)).ToArray();
            var city = walks[CityId];
            var fit = Blocks.Where(b => b.Name == null && b.Next.Length >= 3 && city[b.Id] > 450).Select(b => b.Id).ToArray();
            var best = fit.Take(teams).ToArray();
            var top = float.MinValue;
            for (var tries = 0; tries < 6000; tries++)
            {
                var pick = Enumerable.Range(0, teams).Select(_ => fit[random.Next(fit.Length)]).ToArray();
                var apart = float.MaxValue;
                for (var i = 0; i < teams; i++)
                for (var j = 0; j < i; j++) apart = Math.Min(apart, walks[pick[i]][pick[j]]);
                var uneven = pick.Max(p => city[p]) - pick.Min(p => city[p]);
                var score = Math.Min(apart, teams > 2 ? 800 : 1300) - uneven * 1.5f + (float)random.NextDouble() * 120;
                if (score > top) (top, best) = (score, pick);
            }
            return best;
        }

        /// Scatters the resources, differently each time. Towers and most plain
        /// land have none. One kind is scarce, every home has each kind about
        /// equally near, and the same kind is never side by side.
        void Deal(int[] homes, Random random)
        {
            var walks = homes.Select(Walks).ToArray();
            var around = homes.Select(h => Around(h, 3)).ToArray();
            var free = Blocks.Where(b => b.Home < 0 && !b.City && b.Name == null).Select(b => b.Id).ToArray();
            var scarce = random.Next(4);
            var many = Enumerable.Range(0, 4).Select(k => k == scarce ? R.ScarceSites : R.Sites).ToArray();
            int[] best = null;
            var least = float.MaxValue;
            for (var tries = 0; tries < 1500; tries++)
            {
                var pick = free.OrderBy(_ => random.Next()).Take(many.Sum()).ToArray();
                var close = around.Select(a => pick.Count(a.Contains)).ToArray();
                var uneven = .25f * (close.Max() - close.Min()) + 2 * Math.Max(0, 6 - close.Min());
                for (int k = 0, from = 0; k < 4; from += many[k++])
                {
                    var those = pick.Skip(from).Take(many[k]).ToArray();
                    var near = walks.Select(w => those.Sum(i => 1 / (w[i] + 150))).ToArray();
                    uneven += (near.Max() - near.Min()) / near.Average();
                    uneven += .3f * those.Count(i => Blocks[i].Next.Any(those.Contains));
                    // What a first house and a first mill take should be close by.
                    if (k != scarce) uneven += walks.Sum(w => Math.Max(0, those.Min(i => w[i]) - 320) / 320);
                }
                if (uneven < least) (least, best) = (uneven, pick);
            }
            for (int k = 0, i = 0; k < 4; k++)
                for (var j = 0; j < many[k]; j++) Blocks[best[i++]].Makes = k;
        }

        // ---- building

        public bool Walled(Block b, int against) => b.Walls > 0 && b.Owner != against;
        public float[] Price(Kind kind, Block b) => kind switch
        {
            Kind.House => R.House, Kind.Mortar => R.Mortar, Kind.Mill => R.Mill, Kind.Rail => R.Rail,
            _ => b.Landmark ? R.TowerWalls : R.Walls,
        };
        /// What building it there costs, or upgrading it if that is what would happen.
        public float[] PriceAt(Kind kind, Block b)
        {
            var price = Price(kind, b);
            return Upgrades(b, kind) ? price.Select(p => (float)Math.Round(p * R.Better * b.Built.Count(k => k == kind))).ToArray() : price;
        }

        /// Whether the next thing to do with a kind of building is to make it better.
        /// Houses come first as long as there is room for another.
        public bool Upgrades(Block b, Kind kind) => R.Better > 0 && b.Built.Contains(kind) && !b.Better.Contains(kind) && (kind != Kind.House || b.Built.Count >= R.Slots);
        float Times(Block b, Kind kind) => b.Better.Contains(kind) ? R.BetterTimes : 1;
        public bool Affords(int team, float[] price, int times = 1) => Enumerable.Range(0, 4).All(k => Stock[team][k] >= price[k] * times);

        /// Why something cannot be built there, whatever it costs, or null.
        public string Hinders(int team, Block b, Kind kind)
        {
            if (Over) return "The battle is over";
            if (b.Owner != team) return "You don't hold this tile";
            if (!b.Linked) return "This tile is cut off from your home";
            if (Fighting(b)) return "Not while it's being fought over";
            if (kind == Kind.Rail) return null;
            if (kind == Kind.Walls && b.Home >= 0) return "Nobody can take your home anyway";
            if (kind == Kind.Mill && b.Makes < 0) return "Mills go where there is a resource";
            if (kind == Kind.Walls && MortarOn(b) != null) return "A rival mortar is too close for walls";
            if (Upgrades(b, kind)) return null;
            if (b.Better.Contains(kind)) return "As good as it gets";
            if (kind != Kind.House && b.Built.Contains(kind)) return "Already built here";
            return b.Built.Count >= R.Slots ? "No room: a tile fits two buildings" : null;
        }

        /// A rival's mortar that reaches a block, if there is one.
        public Block MortarOn(Block b) => Around(b.Id, R.MortarReach).Select(i => Blocks[i]).FirstOrDefault(x => x.Owner >= 0 && x.Owner != b.Owner && x.Linked && x.Built.Contains(Kind.Mortar));

        public bool Build(int team, Block b, Kind kind)
        {
            var price = PriceAt(kind, b);
            if (kind == Kind.Rail || Hinders(team, b, kind) != null || !Affords(team, price)) return false;
            for (var k = 0; k < 4; k++) Stock[team][k] -= price[k];
            (Upgrades(b, kind) ? b.Better : b.Built).Add(kind);
            if (kind == Kind.Walls) b.Walls = Stands(b);
            Happened(News.Built, b, team, team);
            return true;
        }

        public float Stands(Block b) => (b.Landmark ? R.TowerWallStands : R.WallStands) * Times(b, Kind.Walls);

        /// The shortest way from one block to another over a team's own land.
        public List<int> Route(int team, int from, int to)
        {
            var back = new Dictionary<int, int> { [from] = from };
            var next = new Queue<int>(back.Keys);
            while (next.Count > 0 && !back.ContainsKey(to))
            {
                var i = next.Dequeue();
                foreach (var n in Blocks[i].Next)
                    if (Blocks[n].Owner == team && !back.ContainsKey(n)) (back[n], _) = (i, Later(next, n));
            }
            if (!back.ContainsKey(to) || from == to) return null;
            var way = new List<int> { to };
            while (way[0] != from) way.Insert(0, back[way[0]]);
            return way;
        }

        static bool Later(Queue<int> next, int n) { next.Enqueue(n); return true; }

        /// How much track is still missing along a way.
        public int Track(List<int> way) => Enumerable.Range(0, way.Count - 1).Count(i => !Blocks[way[i]].Rails.Contains(way[i + 1]));

        /// Joins blocks by rail. From any stop, an army can then reach the troops at all the others.
        public bool LayRail(int team, List<int> way)
        {
            if (way == null || way.Any(i => Hinders(team, Blocks[i], Kind.Rail) != null)) return false;
            var track = Track(way);
            if (track == 0 || !Affords(team, R.Rail, track)) return false;
            for (var k = 0; k < 4; k++) Stock[team][k] -= R.Rail[k] * track;
            for (var i = 0; i + 1 < way.Count; i++)
            {
                var (a, b) = (Blocks[way[i]], Blocks[way[i + 1]]);
                if (a.Rails.Contains(b.Id)) continue;
                a.Rails.Add(b.Id);
                b.Rails.Add(a.Id);
            }
            Happened(News.Built, Blocks[way[way.Count - 1]], team, team);
            return true;
        }

        /// The other blocks that can be reached by rail from one.
        public List<int> Stops(int from)
        {
            var found = new List<int> { from };
            for (var i = 0; i < found.Count; i++)
                foreach (var n in Blocks[found[i]].Rails) if (!found.Contains(n)) found.Add(n);
            found.RemoveAt(0);
            return found;
        }

        /// Blocks within a number of steps.
        public HashSet<int> Around(int from, int steps)
        {
            var all = new HashSet<int> { from };
            for (var s = 0; s < steps; s++) all.UnionWith(all.SelectMany(i => Blocks[i].Next).ToArray());
            return all;
        }

        /// What a team gains of one kind each second.
        public float Income(int team, int kind) => R.HomeMakes + (Blocks[CityId].Owner == team && Blocks[CityId].Linked ? R.CityMakes : 0) + Blocks.Where(b => b.Owner == team && b.Linked && b.Makes == kind).Sum(Yield);
        /// What a block with a resource makes each second, as long as it isn't cut off.
        public float Yield(Block b) => R.Makes * (b.Built.Contains(Kind.Mill) ? R.MillTimes * Times(b, Kind.Mill) : 1);

        /// Troops a block raises each second, and the most it can raise.
        public (float grows, float most) Growth(Block b)
        {
            var (grows, cap) = b.City ? (R.CityGrows, R.CityCap) : b.Home >= 0 ? (R.HomeGrows, R.HomeCap) : b.Name != null ? (R.LandmarkGrows, R.LandmarkCap) : (R.BlockGrows, R.BlockCap);
            var houses = b.Built.Count(k => k == Kind.House) * Times(b, Kind.House);
            return (grows + R.HouseGrows * houses, cap + R.HouseRoom * houses);
        }

        void Raze(Block b)
        {
            b.Built.Clear();
            b.Better.Clear();
            (b.Walls, b.Aim, b.Severed) = (0, -1, b.Rails.Count > 0);
            foreach (var n in b.Rails) Blocks[n].Rails.Remove(b.Id);
            b.Rails.Clear();
        }

        void Work(float dt)
        {
            for (var t = 0; t < Teams; t++)
                for (var k = 0; k < 4; k++) Stock[t][k] += Income(t, k) * dt;
            foreach (var b in Blocks)
            {
                if (b.Walls > 0 && Time - b.HitAt > 8) b.Walls = Math.Min(Stands(b), b.Walls + R.WallMends * dt);
                b.Aim = -1;
                if (b.Owner < 0 || !b.Linked) continue;
                if (!b.Built.Contains(Kind.Mortar)) continue;
                // Fires at the weakest walls in reach.
                var at = Around(b.Id, R.MortarReach).Select(i => Blocks[i]).Where(x => x.Owner >= 0 && Walled(x, b.Owner)).OrderBy(x => x.Walls).FirstOrDefault();
                if (at == null) continue;
                (b.Aim, at.HitAt) = (at.Id, Time);
                if ((at.Walls -= R.MortarHits * Times(b, Kind.Mortar) * dt) > 0) continue;
                at.Walls = 0;
                at.Built.Remove(Kind.Walls);
                at.Better.Remove(Kind.Walls);
                Happened(News.Breached, at, b.Owner, at.Owner);
            }
        }

        /// Call when a commander steps into a block.
        public void Enter(int who, int block)
        {
            var c = Commanders[who];
            c.At = block;
            if (c.Goal == block) c.Goal = -1;
            if (c.Gather && !c.ByHand) PickUp(c);
        }

        /// Whether an army of another team stands there. It has to be beaten before the land.
        public bool Guarded(Commander c) => Commanders.Any(o => o.Team != c.Team && o.At == c.At && o.Army > 0);

        /// Whether someone could attack the block underfoot. One has to be left to hold it.
        public bool CanAttack(int who)
        {
            var (c, b) = (Commanders[who], Blocks[Commanders[who].At]);
            return !Over && c.Army >= 2 && b.Owner != c.Team && b.Home < 0 && !Walled(b, c.Team) && !Guarded(c);
        }

        /// Sends troops against the block underfoot. What they beat stays beaten, and
        /// the block is taken when nobody is left.
        public bool Attack(int who, float troops)
        {
            if (troops <= 0 || !CanAttack(who)) return false;
            var (c, b) = (Commanders[who], Blocks[Commanders[who].At]);
            var cost = Cost(b, c.Team);
            var lost = Math.Min(b.Troops, Math.Min(troops, c.Army - 1) / cost);
            b.FoughtAt = Time;
            c.Army -= lost * cost;
            b.Troops -= lost;
            if (b.Troops > .01f) return true;
            var was = b.Owner;
            var stay = Math.Min(R.Keep, c.Army);
            c.Army -= stay;
            (b.Owner, b.Troops, b.ChangedAt, b.FoughtAt, b.CutAt) = (c.Team, stay, Time, -99, -1); // it is over, so building can begin
            Raze(b);
            Relink();
            Happened(was >= 0 ? News.Lost : News.Took, b, c.Team, was);
            return true;
        }

        /// Moves troops to the army from the block underfoot, or from another one on
        /// its rail; the other way if negative. One always stays. Land cut off from home
        /// takes troops in, but gives none out.
        public bool Move(int who, int troops, int at = -1)
        {
            var (c, here) = (Commanders[who], Blocks[Commanders[who].At]);
            if (at < 0) at = here.Id;
            if (Over || here.Owner != c.Team || at != here.Id && !Stops(here.Id).Contains(at)) return false;
            var b = Blocks[at];
            if (troops == 0 || troops > 0 && !b.Linked || troops > b.Troops - 1 || -troops > c.Army || c.Army + troops > R.ArmyMost) return false;
            (c.Army, b.Troops) = (c.Army + troops, b.Troops - troops);
            return true;
        }

        public void SetGather(int who, bool on)
        {
            var c = Commanders[who];
            c.Gather = on;
            if (on) PickUp(c);
        }

        void PickUp(Commander c)
        {
            var b = Blocks[c.At];
            if (b.Owner != c.Team || !b.Linked || b.Troops <= R.Keep || Over) return;
            var room = Math.Min(b.Troops - R.Keep, R.ArmyMost - c.Army);
            if (room <= 0) return;
            c.Army += room;
            b.Troops -= room;
        }

        /// Leaves part of the army to hold the block underfoot.
        public bool Leave(int who, float share)
        {
            var c = Commanders[who];
            var b = Blocks[c.At];
            var n = (float)Math.Floor(c.Army * share);
            if (b.Owner != c.Team || n < 1 || Over) return false;
            c.Army -= n;
            b.Troops += n;
            return true;
        }

        /// Troops an attacker loses for each defender. Everyone can see it on the board.
        public float Cost(Block b, int team) => (b.Owner >= 0 && b.Linked ? R.Shelter : 1) * (1 + R.Tire * Math.Max(0, Score(team) - 1));

        /// Troops an army loses by taking a block.
        public int Toll(Block b, int team) => (int)Math.Ceiling(b.Troops * Cost(b, team));

        /// Troops an army could pick up from its own block, leaving a few.
        public int Gift(int who, Block b) => !b.Linked ? 0 : (int)Math.Max(0, Math.Min(b.Troops - R.Keep, R.ArmyMost - Commanders[who].Army));

        /// Real seconds since something happened.
        public float Since(float when) => (Time - when) * R.Pace;

        public bool Fighting(Block b) => Time - b.FoughtAt < .6f;

        /// Whether a team knows how many troops a block has. It takes land or an army next door to tell.
        public bool Sees(int team, Block b)
        {
            return b.Owner == team || b.Next.Any(n => Blocks[n].Owner == team) || Commanders.Any(c => c.Team == team && (c.At == b.Id || b.Next.Contains(c.At)));
        }

        /// What someone sees alone. Seeing more because a teammate is near would give
        /// away where that teammate is.
        public bool SeesAlone(int who, Block b)
        {
            var c = Commanders[who];
            return b.Owner == c.Team || b.Next.Any(n => Blocks[n].Owner == c.Team) || c.At == b.Id || b.Next.Contains(c.At);
        }

        /// Seconds until cut-off land is nobody's any more.
        public float CutLeft(Block b) => b.CutAt < 0 ? R.CutLasts : Math.Max(0, R.CutLasts - (Time - b.CutAt));

        /// Whether someone could pick up the troops that were dropped here.
        public bool CanTake(int who)
        {
            var c = Commanders[who];
            return !Over && Drop >= 0 && c.At == Drop && !Guarded(c) && c.Army < R.ArmyMost;
        }

        /// Picks up dropped troops. What can't be carried is left behind for good.
        public bool Take(int who)
        {
            if (!CanTake(who)) return false;
            var c = Commanders[who];
            c.Army = Math.Min(R.ArmyMost, c.Army + R.DropTroops);
            (Drop, dropNext) = (-1, Time + R.DropEvery);
            return true;
        }

        /// Leaves troops at a landmark nobody has walled in, never the same one twice in a row.
        void DropTroops()
        {
            if (Told || R.DropTroops <= 0 || Time < R.DropEvery) return;
            // Walls that went up around them would put them out of reach.
            if (Drop >= 0 && Blocks[Drop].Walls > 0) (Drop, dropNext) = (-1, Time);
            if (Drop >= 0 || Time < dropNext) return;
            var fit = Blocks.Where(b => b.Landmark && b.Home < 0 && b.Walls <= 0).ToArray();
            if (fit.Length == 0) return;
            // Chance enough, and the same again when a kept battle goes on.
            var b = fit[(int)((long)(Time * 7919) % fit.Length)];
            Drop = b.Id;
            Happened(News.Dropped, b, -1, -1);
        }

        public int Count(int team) => Blocks.Count(b => b.Owner == team);
        /// What a block is worth in the end, in plain blocks.
        public int Counts(Block b) => b.Landmark ? R.LandmarkCounts : 1;
        public int Score(int team) => Blocks.Where(b => b.Owner == team).Sum(Counts);
        /// Who has the most land, which wins it, or -1 if that is more than one.
        public int Leader()
        {
            var order = Enumerable.Range(0, Teams).OrderByDescending(Score).ToArray();
            return order.Length > 1 && Score(order[0]) == Score(order[1]) ? -1 : order[0];
        }

        /// Troops a team has on its land and with its people, and what it raises each second.
        public (float troops, float grows) Strength(int team) =>
            (Blocks.Where(b => b.Owner == team).Sum(b => b.Troops) + Commanders.Where(c => c.Team == team).Sum(c => c.Army),
            Blocks.Where(b => b.Owner == team).Select(b => (b, g: Growth(b))).Where(x => x.b.Troops < x.g.most).Sum(x => x.g.grows));

        /// How much a team would lose touch with if it lost a block: what that is worth
        /// in the end, and one more for each that makes something.
        public int Behind(int team, int without)
        {
            var linked = Reach(team, without);
            return Blocks.Where(b => b.Owner == team && b.Linked && b.Id != without && !linked.Contains(b.Id)).Sum(b => Counts(b) + (b.Makes >= 0 ? 1 : 0));
        }

        HashSet<int> Reach(int team, int without = -1)
        {
            var seen = new HashSet<int>();
            var next = new Stack<int>();
            foreach (var b in Blocks)
                if (b.Home == team && b.Id != without && seen.Add(b.Id)) next.Push(b.Id);
            while (next.Count > 0)
                foreach (var n in Blocks[next.Pop()].Next)
                    if (Blocks[n].Owner == team && n != without && seen.Add(n)) next.Push(n);
            return seen;
        }

        void Relink()
        {
            stale = false;
            for (var t = 0; t < Teams; t++)
            {
                var linked = Reach(t);
                foreach (var b in Blocks) if (b.Owner == t) b.Linked = linked.Contains(b.Id);
            }
        }

        public void Tick(float dt)
        {
            if (Over) return;
            Time += dt;
            Work(dt);
            foreach (var b in Blocks)
            {
                if (b.Owner < 0) continue;
                // Land cut off goes on raising troops, and in the end they keep it for themselves.
                var (grows, cap) = Growth(b);
                if (b.Troops < cap) b.Troops = Math.Min(cap, b.Troops + grows * dt);
                if (b.Linked) b.CutAt = -1;
                else if (b.CutAt < 0) b.CutAt = Time;
                else if (!Told && Time - b.CutAt > R.CutLasts)
                {
                    var was = b.Owner;
                    (b.Owner, b.ChangedAt, b.CutAt, stale) = (-1, Time, -1, true);
                    Raze(b);
                    Happened(News.Withered, b, -1, was);
                }
            }
            DropTroops();
            var each = R.Fight * dt;
            Meet(each);
            for (var who = 0; who < Commanders.Length; who++)
                if (!Commanders[who].ByHand) Attack(who, each);
            if (stale) Relink();
        }

        /// Armies that meet fight each other before anything else. Both sides lose
        /// as many, so friends together lose no more than one alone would.
        void Meet(float each)
        {
            foreach (var here in Commanders.Where(c => c.Army > 0 && Blocks[c.At].Home < 0).GroupBy(c => c.At).ToArray())
            {
                var sides = here.GroupBy(c => c.Team).Select(x => x.ToArray()).ToArray();
                if (sides.Length < 2) continue;
                Blocks[here.Key].FoughtAt = Time;
                var lost = Math.Min(each, sides.Min(x => x.Sum(c => c.Army)));
                foreach (var side in sides)
                {
                    var all = side.Sum(c => c.Army);
                    foreach (var c in side)
                        if ((c.Army -= lost * c.Army / all) <= .01f)
                        {
                            c.Army = 0;
                            Happened(News.Beaten, Blocks[c.At], sides.First(x => x != side)[0].Team, c.Team);
                        }
                }
            }
        }
    }
}
