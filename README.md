# Album Fixer

A small Windows app that stops music players splitting one album into several.

![Album Fixer listing albums that need fixing](docs/screenshot.png)

## The problem

Many downloaded MP3s have no **album artist** tag. Some players then group albums by track artist, so an album with guest artists shows up as several albums. Playlists saved as a folder can show up as dozens.

## What it does

- Gives every song on an album the same album artist: the main artist, or "Various Artists" for compilations.
- Turns playlist and mix folders into one album each. It spots likely ones, and you can change the choice under **Mix folders…**
- Keeps an album artist you have already set, as long as the whole album agrees on it.
- Can watch the folder and fix new downloads by itself, starting with Windows. This is off until you tick it.
- Can undo a fix.

Audio, song titles, track artists and cover art are not changed.

## Build and run

You need Windows 10 or 11. There is nothing to install: it builds with the compiler that comes with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File source\build.ps1
```

This makes `Album Fixer.exe` in the main folder. Open it, choose your music folder, check the list and press **Fix albums**. Then copy the music to your player again and rescan its library.

The app keeps `settings.txt` and an `Undo` folder beside the exe, so put it somewhere you can write to.

## How it decides

| Album | Album artist |
|---|---|
| At least 75% of songs share a main artist | That artist |
| No main artist | Various Artists |
| Two artists each have four or more songs under the same title, such as "Greatest Hits" | Kept as separate albums |
| Folder of five or more songs, mostly from different albums | One album named after the folder |

## Safety

Before changing a song, the app saves its original tag. It writes the new version to a temporary file, reads it back to check it, then swaps it in. **Undo last fix** restores the original file exactly, and leaves a song alone if something else has changed it since. The last 20 fixes are kept.

Still, keep a backup of music you care about.

## Limits

- MP3 files with ID3v2.3 or ID3v2.4 tags only. Other music files are listed as skipped.
- It does not add track numbers.
- Players differ. It has been confirmed on one player, a Fosi Audio DAP Neo. A player that ignores album artist will still split albums.

## Tests

```powershell
powershell -ExecutionPolicy Bypass -File tests\test.ps1
```

The tests make their own small files in a temporary folder.

## License

[MIT](LICENSE)