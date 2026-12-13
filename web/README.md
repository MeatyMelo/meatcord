# Meatcord web app (iPhone / iPad)

A copy of the desktop `meatcord.html` adapted to run in Safari and from a
home-screen icon. The desktop version in the folder above is untouched.

## What's different from the desktop version
- Android look on iPhone and iPad: a drafts home screen with New video, a
  full-screen camera with labelled round tools down the right (Flip, Mirror,
  Adjust, Mic, Media, more behind the arrow), Normal / Split / PiP tabs over the
  record button, a strip of take thumbnails, and an editor with Done / Export,
  a filmstrip timeline with yellow trim handles, a bottom toolbar and bottom
  sheets. Add ?skin=0 to the address to get the older layout, or ?skin=1 on a
  PC to preview the Android look.
- Takes record with Safari's own H.264 encoder (MP4).
- Drafts are kept inside the web app's storage (no folder picker in Safari).
  Deleting the home-screen icon deletes them.
- Finished videos come up in a "Your video is ready" bar: tap Save, then
  Save Video, and they go to Photos.
- OBS is hidden on touch devices.
- Works offline once opened (sw.js caches the app).

## Files
index.html, manifest.webmanifest, sw.js, icon-180.png, icon-192.png, icon-512.png.
Upload all of them together to any HTTPS host. Safari only allows the camera
over HTTPS, so opening the file directly or over plain http:// on your Wi-Fi won't work.

## Install on iPhone / iPad
1. Open the hosted address in Safari.
2. Tap Share, then Add to Home Screen, then Add.
3. Open Meatcord from the new icon and allow Camera and Microphone.

## Updating
Upload the new files over the old ones. If a change doesn't show up, bump
VERSION in sw.js, then close and reopen the app.
