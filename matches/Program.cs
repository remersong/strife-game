using System;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Strife.Matches;
using Match = Strife.Matches.Match;

// Plays matches, and keeps nothing. It is handed a match and what somebody does in
// it, plays it up to now, and hands it back. Only worker.js can reach it, which
// keeps the matches and guards the door.

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 1 << 20);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.IncludeFields = true);
var app = builder.Build();

Turn No(int status, string why) => new() { status = status, body = new { error = why } };
bool Name(string n) => n != null && Regex.IsMatch(n, @"^[\p{L}\p{N}][\p{L}\p{N} _.'-]{0,15}$");

app.MapGet("/health", () => "ok");

app.MapPost("/make", (Job job) => Enter(new Match(job.code), job.ask.name));
app.MapPost("/join", (Job job) => Match.Old(job.kept) ? No(404, "No match has that code.") : Enter(new Match(job.kept), job.ask.name));

Turn Enter(Match m, string name)
{
    if (!Name(name)) return No(400, "Names are 1 to 16 letters or numbers.");
    if (m.Started) return No(409, "That match has begun.");
    var key = m.Join(name);
    return key == null ? No(409, "That match is full.") : new Turn { body = new { key }, kept = m.Save() };
}

// Everything during a match is one request: where the player is, perhaps something
// to do there, and the answer is how things stand.
app.MapPost("/play", (Job job) =>
{
    if (Match.Old(job.kept)) return No(401, "That match is gone.");
    var (m, ask) = (new Match(job.kept), job.ask);
    var seat = m.Find(Match.Hash(job.key ?? ""));
    if (seat == null) return No(401, "That match is gone.");
    var ok = true;
    if (!m.Started)
    {
        ok = ask.act switch
        {
            null or "" => true,
            "team" => m.Team(seat, ask.kind, ask.team),
            "drop" => m.Drop(seat, ask.kind),
            "start" => m.Start(seat, ask.homes, ask.hours),
            _ => false,
        };
        if (m.Find(seat.key) == null) return new Turn { body = new { ok }, kept = m.Save() }; // gone
    }
    else
    {
        m.Advance(DateTime.UtcNow);
        ok = ask.at < 0 || m.Walk(seat, ask.at);
        if (ok) ok = ask.act switch
        {
            null or "" => true,
            "attack" => m.Attack(seat, ask.troops),
            "take" => m.Take(seat),
            "move" => m.Move(seat, ask.troops, ask.tile),
            "build" => m.Build(seat, ask.kind),
            "rail" => m.Rail(seat, ask.tile),
            _ => false,
        };
    }
    return new Turn { body = new { ok, view = m.See(seat, ask.since) }, kept = m.Save() };
});

app.Run();

namespace Strife.Matches
{
    /// What a phone asks for. Not every field means something every time.
    public class Ask { public string name, act; public int team, at = -1, since, troops, tile, kind, hours; public int[] homes; }
    public class Job { public string code, key; public Ask ask; public Match.Kept kept; }
    /// The answer for the phone, and the match to keep, unless it is unchanged.
    public class Turn { public int status = 200; public object body; public Match.Kept kept; }
}
