using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace Strife
{
    /// Talks to the game server. Field names match its JSON.
    public static class Server
    {
        [Serializable] public class Me { public string id, handle, team, team_name, join_code; public int color; }
        [Serializable] public class Area
        {
            public long id;
            public string name, starts_at, ends_at;
            public bool open, closed;
            public int round, carrying;
            public float reach;
            public Site[] sites;
            public Crate[] crates;
            public Team[] teams;
        }
        [Serializable] public class Site
        {
            public long id, zone;
            public bool city;
            public string name, owner;
            public double lat, lng;
            public int troops = -1; // -1 when too far away to see
        }
        [Serializable] public class Crate { public long id, site; public double lat, lng; public int left; public bool claimed; }
        [Serializable] public class Team { public string id, name; public int color; }
        [Serializable] public class Score { public string team, name; public int color, cities; public float points; }
        [Serializable] public class Result { public string @event; public long site; public int troops, garrison, carrying; }
        [Serializable] public class Update { public string type, team, prev; public long site; }
        [Serializable] public class MapReply { public Area[] areas; }
        [Serializable] public class ScoreReply { public int round; public Score[] scores; }
        [Serializable] public class Action { public string request_id, kind, to; public double lat, lng; public long site, crate; public int troops; }
        [Serializable] class Token { public string token; }
        [Serializable] class Handle { public string handle; }
        [Serializable] class Name { public string name; }
        [Serializable] class Code { public string code; }
        [Serializable] class Problem { public string error, message; }
        [Serializable] class None { }

        /// Something went wrong, in words for the player.
        public class Trouble : Exception
        {
            public readonly string Code;
            public Trouble(string code, string words) : base(words) => Code = code;
        }

        static readonly Dictionary<string, string> Words = new()
        {
            ["bad_handle"] = "Names are 3 to 20 letters, numbers or underscores.",
            ["bad_team_name"] = "Team names are 3 to 24 characters.",
            ["name_taken"] = "Another team has that name.",
            ["bad_join_code"] = "No team has that code.",
            ["team_full"] = "That team is full.",
            ["too_far"] = "You're too far away.",
            ["too_fast"] = "You moved too fast. Wait a moment.",
            ["closed_hours"] = "The game is closed for the night.",
            ["area_closed"] = "This area isn't open yet.",
            ["round_not_running"] = "The next round hasn't started yet.",
            ["bad_amount"] = "There aren't that many troops now.",
            ["not_owner"] = "Your team doesn't hold this any more.",
            ["own_site"] = "Your team already holds this.",
            ["crate_claimed"] = "That crate is empty now.",
            ["carry_full"] = "You can't carry any more.",
            ["offline"] = "Can't reach the game. Trying again.",
        };

        const string TokenKey = "token";
        static string address, key;

        public static bool SignedIn => PlayerPrefs.HasKey(TokenKey);
        public static void SignOut() => PlayerPrefs.DeleteKey(TokenKey);

        /// The address and practice key are written into the app when it is built.
        static void Load()
        {
            if (address != null) return;
            var lines = (Resources.Load<TextAsset>("Local/server")?.text ?? "").Split('\n');
            address = Application.isEditor ? Environment.GetEnvironmentVariable("STRIFE_SERVER") ?? "http://127.0.0.1:8090" : lines[0].Trim();
            key = lines.Length > 1 ? lines[1].Trim() : "";
        }

        public static async Awaitable SignIn(string handle)
        {
            var reply = await Send<Token>("POST", "/v1/dev/login", new Handle { handle = handle });
            PlayerPrefs.SetString(TokenKey, reply.token);
            PlayerPrefs.Save();
        }

        public static Awaitable<Me> WhoAmI() => Send<Me>("GET", "/v1/me");
        public static async Awaitable CreateTeam(string name) => await Send<None>("POST", "/v1/teams", new Name { name = name });
        public static async Awaitable JoinTeam(string code) => await Send<None>("POST", "/v1/teams/join", new Code { code = code });
        public static Awaitable<ScoreReply> Scores(long area) => Send<ScoreReply>("GET", $"/v1/areas/{area}/scores");

        public static async Awaitable<Area[]> Map(double lat, double lng) =>
            (await Send<MapReply>("GET", FormattableString.Invariant($"/v1/map?lat={lat:0.0000000}&lng={lng:0.0000000}"))).areas;

        /// Repeats itself if the reply gets lost: the server acts on each request only once.
        public static async Awaitable<Result> Act(Action action)
        {
            action.request_id = Guid.NewGuid().ToString();
            for (var tries = 1; ; tries++)
            {
                try { return await Send<Result>("POST", "/v1/actions", action); }
                catch (Trouble t) when (t.Code == "offline" && tries < 3) { }
                await Awaitable.WaitForSecondsAsync(tries);
            }
        }

        static async Awaitable<T> Send<T>(string method, string path, object body = null)
        {
            Load();
            using var request = new UnityWebRequest(address + path, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 8 };
            if (body != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if (path.StartsWith("/v1/dev/")) request.SetRequestHeader("X-Strife-Key", key);
            else request.SetRequestHeader("Authorization", "Bearer " + PlayerPrefs.GetString(TokenKey));
            await request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success) return JsonUtility.FromJson<T>(request.downloadHandler.text);
            if (request.result != UnityWebRequest.Result.ProtocolError) throw new Trouble("offline", Words["offline"]);
            Problem p = null;
            try { p = JsonUtility.FromJson<Problem>(request.downloadHandler.text); }
            catch (ArgumentException) { } // not from our server
            var code = p?.error ?? "";
            throw new Trouble(code, Words.TryGetValue(code, out var words) ? words : "Something went wrong. Try again.");
        }

        /// Listens for captures and attacks until cancelled or cut off.
        public static async Awaitable Listen(long area, System.Action<Update> heard, CancellationToken stop)
        {
            Load();
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + PlayerPrefs.GetString(TokenKey));
            await socket.ConnectAsync(new Uri(address.Replace("http", "ws") + $"/v1/areas/{area}/live"), stop);
            var buffer = new byte[4096];
            while (true)
            {
                var length = 0;
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), stop);
                    length += part.Count;
                } while (!part.EndOfMessage && length < buffer.Length);
                if (part.MessageType == WebSocketMessageType.Close) return;
                heard(JsonUtility.FromJson<Update>(Encoding.UTF8.GetString(buffer, 0, length)));
            }
        }
    }
}
