# Chromecast Sessions (Jellyfin plugin)

Shows Chromecast streams in Jellyfin's dashboard, also when the app that started them is closed.

Apps such as Streamyfin give a Chromecast a plain video address. Only the app tells Jellyfin what is playing, so once
it closes, the stream disappears from the dashboard while it keeps playing. This plugin recognises the Chromecast's own
requests for video and keeps a "Chromecast" device in the dashboard for as long as they come.

- A Chromecast doesn't say when it pauses or stops. After 30 quiet seconds it shows as paused, after 5 minutes it's gone.
- The position is what the Chromecast last fetched, so it runs a little ahead of the screen. Files that play without
  conversion show no position, and stay "playing" during a pause.
- Nothing is shown twice: while the app reports the playback itself, only the app is listed.
- It's display only. It can't pause or stop the stream, and it doesn't change watch history or resume points. Jellyfin's
  activity log does get "is online from Chromecast" lines.

Needs Jellyfin 12.2+. There are no settings.

```sh
./build.sh test
./build.sh package   # dist/Chromecast Sessions_1.0.0.0/ and a zip
```
