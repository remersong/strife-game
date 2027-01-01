using System;
using System.Text;
using Strife.Practice;
using UnityEngine;
using UnityEngine.Networking;

namespace Strife
{
    /// Talks to the match server; see matches/Program.cs. It is told which tile the
    /// player is on, and never a location.
    public static class Matches
    {
        [Serializable] public class Ask { public string name, act; public int team, at = -1, since, troops, tile, kind, hours; public int[] homes; }
        [Serializable] public class Seat { public string name; public int team; public bool you; }
        [Serializable] public class News { public int id, kind, tile, by, was; }
        [Serializable] public class View
        {
            public string code;
            public int side; // which team the player is on, as the seats count them
            public float hours;
            public bool started, over, host;
            public Seat[] seats;
            public Battle.State state;
            public News[] news;
        }
        [Serializable] class Reply { public bool ok; public View view; }
        [Serializable] class Key { public string key; }
        [Serializable] class Problem { public string error; }

        /// Something went wrong, in words for the player.
        public class Trouble : Exception
        {
            public readonly long Status; // 0 if the server could not be reached
            public Trouble(long status, string words) : base(words) => Status = status;
        }

        const string KeyKey = "match.key";
        static string address, appKey;

        /// Whether the player has a place in a match.
        public static bool In => PlayerPrefs.GetString(KeyKey) != "";
        public static bool Ready { get { Load(); return address != ""; } }

        /// Written into the app when it is built.
        static void Load()
        {
            if (address != null) return;
            var lines = (Resources.Load<TextAsset>("Local/matches")?.text ?? "").Split('\n');
            address = Application.isEditor ? Environment.GetEnvironmentVariable("STRIFE_MATCHES") ?? "" : lines[0].Trim();
            appKey = Application.isEditor ? Environment.GetEnvironmentVariable("STRIFE_KEY") ?? "" : lines.Length > 1 ? lines[1].Trim() : "";
        }

        public static async Awaitable Make(string name) => Keep(await Send<Key>("/matches", new Ask { name = name }));
        public static async Awaitable Join(string code, string name) => Keep(await Send<Key>($"/matches/{UnityWebRequest.EscapeURL(code)}/join", new Ask { name = name }));

        static void Keep(Key reply)
        {
            PlayerPrefs.SetString(KeyKey, reply.key);
            PlayerPrefs.SetInt("match.heard", 0);
            PlayerPrefs.DeleteKey("match.side");
            PlayerPrefs.DeleteKey("match.met");
            PlayerPrefs.Save();
        }

        public static void Leave()
        {
            PlayerPrefs.DeleteKey(KeyKey);
            PlayerPrefs.DeleteKey("match.side");
            PlayerPrefs.Save();
        }

        public static async Awaitable<(bool ok, View view)> Tell(Ask ask)
        {
            var r = await Send<Reply>("/match", ask);
            return (r.ok, r.view);
        }

        static async Awaitable<T> Send<T>(string path, Ask ask)
        {
            Load();
            using var request = new UnityWebRequest(address + path, "POST") { downloadHandler = new DownloadHandlerBuffer(), uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(ask))), timeout = 25 }; // it may have to wake up first
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("X-Strife-Key", appKey);
            request.SetRequestHeader("Authorization", "Bearer " + PlayerPrefs.GetString(KeyKey));
            await request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success) return JsonUtility.FromJson<T>(request.downloadHandler.text);
            if (request.result != UnityWebRequest.Result.ProtocolError) throw new Trouble(0, "Can't reach the match. Trying again");
            string words = null;
            try { words = JsonUtility.FromJson<Problem>(request.downloadHandler.text)?.error; }
            catch (ArgumentException) { } // not from our server
            throw new Trouble(request.responseCode, string.IsNullOrEmpty(words) ? "Something went wrong. Try again" : words);
        }
    }
}
