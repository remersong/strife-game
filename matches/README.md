# Match server

Plays matches between two teams of up to four, over twelve hours or less. One player
makes a match and gives the others its code, then sorts the teams and picks both
starting tiles; resources are dealt after that. Phones tell it which tile they are on, never a location, and it
tells nobody where anyone else is.

It runs on Cloudflare. `worker.js` is the door, and keeps each match in a Durable
Object. The container compiles the app's own rules (`client/Assets/Strife/Practice`):
it is handed a match, plays it up to now, and hands it back. It keeps nothing, and
sleeps while nobody plays. `wrangler.jsonc`, in the root, describes it all.

    npx wrangler dev --port 8097       # here, with STRIFE_KEY=<16 or more characters> in .dev.vars
    python3 matches/test.py http://127.0.0.1:8097 <the same key>
    npx wrangler deploy                # needs Docker
    npx wrangler secret put STRIFE_KEY # once

`gap.py` times coming back after half a day. The app needs `STRIFE_MATCHES=<address>`
and `STRIFE_KEY=<key>` in `.env` when it is built.
