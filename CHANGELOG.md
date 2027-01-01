# Changelog

## 1.0.2

- Downloading never touches a file you already have. On some sites, saving the MP3 of a video deleted the video saved earlier, and a second song with the same name changed the first one.
- Videos with the same name that download at the same time each get their own file. So do two parts of one video.
- Converted photos keep their color profile, so pictures from a phone no longer look pale. JPEG, WebP and PNG also keep the camera details and the place.
- Old TV and camcorder recordings lose their stripes. You can turn that off under Picture.
- Videos from an iPhone keep the place where they were filmed.
- Photos are converted several at once.
- Converting to the same format is no longer called pointless when the file gets much smaller.
- The convert list is still there after a restart. Unfinished conversions go on if you want them to.
- The PC doesn't go to sleep while something is downloading or converting.
- After an update, the browser extension works again at once. Until now it found no SOURDOH until the next restart.
- yt-dlp and update checks also run on time when SOURDOH stays open in the tray for days.
- With two people signed in to one PC, links and logins from the browser no longer reach the SOURDOH of the other one.
- When AV1 encoding fails, you now see the real reason.
- A frame rate limit no longer costs resolution.
- Plugging the PC in no longer starts downloads you paused yourself.
- Folder names with $ or % work, and playlist numbers go to the file instead of its folder.
- The queue and the history are safe when another program has their file open at the start.

## 1.0.1

- The highlight of the selected tab stays in its place and no longer crosses the other names. Only the small line below it slides.
- Check for updates automatically is one list now: Off, Daily, Weekly or Monthly.
- A helper program can no longer stay behind when SOURDOH closes at the wrong moment. It kept its file locked, so uninstalling left it in the temporary folder.

## 1.0.0

- Download video, audio, thumbnails and subtitles from about 1,750 sites, with presets, playlists and channels.
- A queue that pauses, goes on after a restart, keeps quiet hours and waits when the drive runs low.
- A converter that tells you time, size and whether it's worth it before you start.
- A browser extension that wears SOURDOH's theme and accent color.
- Looks for updates every day, week or month, as you choose in Settings › About. One click installs them, or they install by themselves.
- Installs for you alone, without admin rights. yt-dlp, FFmpeg and Deno come with it, so there is nothing else to set up.
