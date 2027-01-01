#pragma warning disable CS0649 // filled in from JSON
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Strife.Practice;

namespace Strife.Matches
{
    /// Someone's place in a match.
    public class Seat { public string name, key; public int team; public bool you; } // key is a hash: the phone has the real one

    /// Something that happened, as one team is told about it.
    public class News { public int id, kind, tile, by, was; }

    /// What a phone is sent. In the battle and the news, its own player and team
    /// always come first; the seats and side are as they are for everyone.
    public class View
    {
        public string code;
        public int side; // which team the player is on
        public float hours;
        public bool started, over, host;
        public long ends; // unix seconds
        public Seat[] seats;
        public Battle.State state;
        public News[] news;
    }

    /// One match between two teams.
    public class Match
    {
        /// A whole match, as it is kept between requests.
        public class Kept { public string code; public int told; public float hours; public Seat[] seats; public long at; public Battle.State state; public News[] news; public Leg[] legs; }
        /// How far someone may still walk right now.
        public class Leg { public int who; public float meters; public long at; }

        public const int Teams = 2, Most = 4;
        const float Step = .01f; // of battle, about half a second
        // Meters a second someone may move, how far at first, and how much adds up
        // while the phone is in a pocket.
        const float Pace = 6, Saved = 500, MostSaved = 5000;

        public string Code { get; private set; }
        public DateTime At { get; private set; } = DateTime.UtcNow; // up to when it has been played
        public bool Over => battle?.Over == true;
        public bool Started => battle != null;
        readonly List<Seat> seats = new();
        int told;
        float hours = 12;
        Battle battle;
        readonly List<News> news = new();
        readonly Dictionary<int, (float meters, DateTime at)> legs = new();

        public Match(string code) => Code = code;

        public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

        /// Takes a place on the smaller team, or returns null if the match is full or has begun.
        public string Join(string name)
        {
            if (Started || seats.Count >= Teams * Most) return null;
            var key = Code + "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var team = seats.Count(s => s.team == 1) < seats.Count(s => s.team == 0) ? 1 : 0;
            seats.Add(new Seat { name = name, team = team, key = Hash(key) });
            return key;
        }

        bool Hosts(Seat who) => !Started && seats.IndexOf(who) == 0;

        /// The host puts someone on a team.
        public bool Team(Seat who, int seat, int team)
        {
            if (!Hosts(who) || seat < 0 || seat >= seats.Count || team < 0 || team >= Teams || seats.Count(s => s.team == team) >= Most) return false;
            seats[seat].team = team;
            return true;
        }

        /// Gives up a place before the start, one's own or as the host anybody's. The
        /// next in line hosts if the host goes.
        public bool Drop(Seat who, int seat)
        {
            if (Started || seat >= seats.Count || seat >= 0 && !Hosts(who)) return false;
            seats.Remove(seat < 0 ? who : seats[seat]);
            return true;
        }

        public Seat Find(string hash) => seats.FirstOrDefault(s => s.key == hash);

        /// The host begins it, having chosen both homes. Only now are resources dealt.
        public bool Start(Seat who, int[] homes, int lasts)
        {
            if (!Hosts(who) || lasts is not (3 or 6 or 12) || Enumerable.Range(0, Teams).Any(t => seats.All(s => s.team != t))) return false;
            var blocks = Board.Blocks();
            if (homes?.Length != Teams || homes.Distinct().Count() != Teams || homes.Any(h => h < 0 || h >= blocks.Length || blocks[h].Landmark)) return false;
            hours = lasts;
            battle = new Battle(Battle.Rules.Lasting(hours), blocks, homes, seats.Select(s => s.team).ToArray(), new Random());
            for (var i = 0; i < seats.Count; i++) battle.Commanders[i].Name = seats[i].name;
            At = DateTime.UtcNow;
            Ready();
            return true;
        }

        /// Which of the battle's commanders someone is.
        int Who(Seat seat) => seats.IndexOf(seat);

        void Ready()
        {
            foreach (var c in battle.Commanders) c.ByHand = true;
            battle.Happened += (kind, b, by, was) =>
            {
                news.Add(new News { id = ++told, kind = (int)kind, tile = b.Id, by = by, was = was });
                if (news.Count > 200) news.RemoveAt(0);
            };
        }

        /// Plays up to now, whether that is a second or half a day.
        public void Advance(DateTime now)
        {
            if (!Started || Over) { At = now; return; }
            // Long gaps go in bigger steps, as small as the practice battle's.
            var size = now - At > TimeSpan.FromMinutes(5) ? .05f : Step;
            var step = TimeSpan.FromSeconds(size * battle.R.Pace);
            while (now - At >= step && !battle.Over)
            {
                At += step;
                battle.Tick(size);
            }
        }

        // ---- what someone does. Each says whether it was possible.

        /// Someone stands on another tile. Only the tile is ever told, not a location.
        /// With the phone in a pocket they can have come a long way since the last time.
        public bool Walk(Seat seat, int tile)
        {
            var who = Who(seat);
            var c = battle.Commanders[who];
            if (tile == c.At) return true;
            if (Over || tile < 0 || tile >= battle.Blocks.Length || battle.Walled(battle.Blocks[tile], c.Team)) return false;
            var now = DateTime.UtcNow;
            // Nobody knows where they are when it begins, so the first tile can be any.
            if (!legs.TryGetValue(who, out var l)) legs[who] = (Saved, now);
            else
            {
                // From the edge of one tile to the next can be short, but not time after time.
                var meters = Math.Min(MostSaved, l.meters + (float)(now - l.at).TotalSeconds * Pace);
                var needs = Battle.Distance(battle.Blocks[c.At], battle.Blocks[tile]) / 2;
                legs[who] = (meters < needs ? meters : meters - needs, now);
                if (meters < needs) return false;
            }
            battle.Enter(who, tile);
            return true;
        }

        public bool Attack(Seat seat, int troops) => battle.Attack(Who(seat), troops);

        /// Picks up the troops that were left at a landmark.
        public bool Take(Seat seat) => battle.Take(Who(seat));

        public bool Move(Seat seat, int troops, int from) => from >= 0 && from < battle.Blocks.Length && battle.Move(Who(seat), troops, from);

        /// Everybody builds only on the tile they stand on.
        public bool Build(Seat seat, int kind) => kind is >= 0 and < (int)Battle.Kind.Rail && battle.Build(seat.team, Here(seat), (Battle.Kind)kind);

        public bool Rail(Seat seat, int to)
        {
            if (to < 0 || to >= battle.Blocks.Length || to == Here(seat).Id || NoRail(seat)) return false;
            var way = battle.Route(seat.team, Here(seat).Id, to);
            return way != null && battle.LayRail(seat.team, way);
        }

        bool NoRail(Seat seat) => battle.Hinders(seat.team, Here(seat), Battle.Kind.Rail) != null;
        Battle.Block Here(Seat seat) => battle.Blocks[battle.Commanders[Who(seat)].At];

        // ---- what someone is told

        public View See(Seat seat, int since)
        {
            int Turn(int team) => team < 0 ? team : (team - seat.team + Teams) % Teams;
            var v = new View
            {
                code = Code, side = seat.team, hours = hours, started = Started, over = Over, host = seats.IndexOf(seat) == 0, news = Array.Empty<News>(),
                seats = seats.Select(s => new Seat { name = s.name, team = s.team, you = s == seat }).ToArray(),
            };
            if (!Started) return v;
            v.state = battle.See(Who(seat));
            v.ends = new DateTimeOffset(At).ToUnixTimeSeconds() + (long)(battle.Left * battle.R.Pace);
            // What happens between others elsewhere stays unknown, except at landmarks.
            v.news = news.Where(n => n.id > since && (n.by == seat.team || n.was == seat.team || battle.Blocks[n.tile].Landmark))
                .Select(n => new News { id = n.id, kind = n.kind, tile = n.tile, by = Turn(n.by), was = Turn(n.was) }).ToArray();
            return v;
        }

        // ---- keeping it

        /// Whether it was kept by older rules, and can't go on.
        public static bool Old(Kept k) => k.hours == 0 || k.state != null && k.state.rules != Battle.Version;

        public Kept Save() => new()
        {
            code = Code, hours = hours, told = told, seats = seats.ToArray(), at = new DateTimeOffset(At).ToUnixTimeMilliseconds(), state = battle?.Save(),
            news = news.ToArray(),
            legs = legs.Select(l => new Leg { who = l.Key, meters = l.Value.meters, at = new DateTimeOffset(l.Value.at).ToUnixTimeMilliseconds() }).ToArray(),
        };

        public Match(Kept kept) : this(kept.code)
        {
            (At, told, hours) = (DateTimeOffset.FromUnixTimeMilliseconds(kept.at).UtcDateTime, kept.told, kept.hours);
            seats.AddRange(kept.seats);
            news.AddRange(kept.news);
            foreach (var l in kept.legs) legs[l.who] = (l.meters, DateTimeOffset.FromUnixTimeMilliseconds(l.at).UtcDateTime);
            if (kept.state == null) return;
            battle = new Battle(Battle.Rules.Lasting(hours), Board.Blocks(), kept.state);
            Ready();
        }
    }

    /// The zone all matches are played in.
    public static class Board
    {
        class File { public Shape[] blocks; }
        class Shape { public string name; public bool city; public double lat, lng; public int[] next; }
        static readonly File file = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "practice.json")), new JsonSerializerOptions { IncludeFields = true });

        public static Battle.Block[] Blocks()
        {
            double lat = file.blocks.Average(s => s.lat), lng = file.blocks.Average(s => s.lng);
            return file.blocks.Select((s, i) => new Battle.Block
            {
                Id = i, Name = string.IsNullOrEmpty(s.name) ? null : s.name, City = s.city, Next = s.next,
                X = (float)((s.lng - lng) * 111320 * Math.Cos(lat * Math.PI / 180)), Y = (float)((s.lat - lat) * 110574),
            }).ToArray();
        }
    }
}
