# Animated Film Posters changelog

All notable changes to Animated Film Posters (called Medic Posters until 1.3.2) are recorded here. The newest version is at the top.
Jellyfin Animated Posters, the library covers plugin in this repository, has its own changelog.

## [1.6.0] – 2026-12-28

### Added
These match what the Library Cover Maker page can do.
- **Darken the picture.** Posters and covers each have a **Darken picture** setting, from not at all (as before) to 70%, which darkens the whole picture so the title stands out, as well as the band behind the title.
- **A still picture instead of an animation.** Tick it under Posters or Library covers and each one is a single frame from its first moment, with all 256 colours a GIF can have. It's much smaller and is best for Fire TV sticks, smart TVs and other slow devices. Moments and fades don't apply to a still.
- **Zoom and move each picked moment.** Every moment you pick under **Your own text and moments** has **Zoom** (up to 300%), **Left to right** and **Top to bottom** sliders, and its still shows the part of the frame that will be used.
- **Fewer colours.** Colours now go down to 16 and 32, for the smallest files.

## [1.5.2] – 2026-12-26

### Fixed
- **Library covers come back after a scan.** A library whose media folder has a picture of its own at the top (a `poster.jpg`, `folder.jpg` and the like) lost its animated cover on every library scan, as Jellyfin put that picture on the library instead, and the plugin then left it alone as if you'd changed it. The animated cover is now put back a moment after any scan, and once when Jellyfin starts, for covers a scan swapped out before. A cover you change yourself under **Edit images** is still left alone.

## [1.5.1] – 2026-12-15

### Fixed
- **Pictures of picked moments.** When the still of a moment can't be made, FFmpeg now tries again by reading the video up to that time from its first real video track, which works on files it can't jump straight into. If there's still no picture, the box says why under **No picture for this moment** (for example a missing file, or FFmpeg's own error), and the same reason goes to Jellyfin's log.

## [1.5.0] – 2026-12-13

### Added
- **Theme songs.** Switch on **Make theme songs** under Settings → Theme songs, and each film and series gets a theme song that Jellyfin plays on its page (in the website, Jellyfin Desktop and Android TV, for anyone with **Theme songs** on under their own Settings → Display). It's cut from the title itself with Jellyfin's own FFmpeg: a series gets its opening titles music, found from the intro markers of Intro Skipper or another segment provider, or a chapter called something like "Opening", and a film gets the start of its end credits, which is usually the score. It's put in the title's folder as `theme.mp3`, about half a megabyte each, and takes a second or two of processor time; no graphics card is used. It's off until you switch it on, as it's the only thing the plugin writes into your media folders.
- **Your theme songs are kept.** A title that already has a `theme.mp3` (or `.flac` and so on) or a `theme-music` folder is left alone, and so is a film that shares its folder with other films, as the song would play for all of them. Streams and libraries left out, such as IPTV ones, get none.
- **Try one, and pick the spot.** Under **Theme songs** on the plugin's page, pick a film or series and preview its theme song, or type where it should start (and for a series, which episode). **Use this one** puts it in, and making them all again keeps the spot you picked.
- **Take them away.** **Take away** under any theme song, or **Take away all theme songs**, deletes only the `theme.mp3` files the plugin made, checked against what it wrote, so one you've changed or replaced since stays.
- **A Make theme songs scheduled task** runs each night at 3:30, and new films and series get theme songs within minutes, along with their posters.

## [1.4.6] – 2026-12-13

### Fixed
- **Picking an episode for a series moment.** A series kept in more than one folder (for example a show that a download tool put in a second root folder) showed only some of its episodes, or none, so the episode list could stay on "A random episode". Its episodes are now found in every folder, for the episode list and for random moments. A series whose episodes are all streams (.strm files or web addresses) now says it has no episodes to pick, and the list says when it is still loading.

## [1.4.5] – 2026-11-10

### Added
- **New films and series get a poster within minutes.** Once nothing new has been added for 10 minutes, each new film, series or video gets its poster, and so does a series whose first episodes have just arrived, instead of waiting for the nightly run. More than 25 at once, such as a new library's first scan, are left to the nightly run. It's on by default; untick **New films and series** under Posters to turn it off.

### Fixed
- **No more fighting over library covers with Jellyfin Animated Posters.** With both plugins installed, each replaced the other's library covers, and Jellyfin Animated Posters pinned the library whenever its cover was changed from outside. Animated Film Posters now leaves library covers to Jellyfin Animated Posters while it's installed and enabled: the cover buttons are off and the page says why. Posters are made as usual.
- **The catalogue address in the README** had a typo (`Jellfin`). It worked through a redirect, but the right address is now shown.

## [1.4.4] – 2026-10-26

1.4.3 was never released, so everything below is new in this version.

### Added
- **Pick an episode and its time.** A series picked as a moment, for a library cover or a series' own poster, now has a choice of episode: **A random episode**, or any of its episodes by season and number. With an episode chosen, set where the moment starts with the slider or by typing its time, as for a film, with a still of that frame.
- **Series posters can have their own moments.** **Add a moment** now works for a series too, so its poster can be cut from the episodes and times you choose. With none picked, it still takes random episodes.

## [1.4.2] – 2026-10-26

### Fixed
- **Typing a title finds it in big libraries.** The list of titles holds the first 5000 from A to Z, so on servers with more, such as ones with IPTV libraries, a title further down the alphabet like Solo Leveling showed "Nothing matches what you typed". What you type is now also searched for on the server, so every title can be found.
- **No IPTV titles in the lists.** Libraries left out under Libraries, such as IPTV ones, and streams (web links and .strm files) are no longer offered when picking titles, since there's nothing to cut moments from. This also keeps the lists much shorter.

## [1.4.1] – 2026-10-25

1.4.0 was never released, so everything below is new in this version.

### Added
- **A list of titles to pick from.** Next to each box for choosing a film or series there's **Show list**, which lists them all, and typing in the box narrows the list as you type.
- **Type the time of a moment.** Each picked moment has a box for its start time, such as `1:23:45` or `42:10`, as well as the slider. A time past the end of the film stops at its last second.
- **Prefer action and fight scenes.** A new setting, for posters and covers separately, that tries three spots for each moment in a video and keeps the ones where the picture moves most, which are mostly action and fights. It makes each poster a little slower. Moments you picked yourself are kept.

### Changed
- **Finding a title is quicker and finds more.** The titles are fetched once and searched on the page, so the list answers as you type. A title is found when every word you type is anywhere in its name or year, in any order, ignoring capitals, accents and punctuation, so `knight dark` finds The Dark Knight and `amelie` finds Amélie.

### Fixed
- **A series poster gets all its moments.** A series with fewer episodes than moments, such as three episodes and six moments, used to get one moment per episode and so fewer than asked for. It now takes the rest from the same episodes at other spots. Library covers with only a few videos in them do the same.

## [1.3.3] – 2026-10-23

### Changed
- **Medic Posters is now called Animated Film Posters**, in the catalogue, the Dashboard menu, its page and Scheduled Tasks. It is the same plugin with the same ID, so it updates in place and keeps your posters, covers and settings.

## [1.3.2] – 2026-10-20

### Changed
- **Medic Posters has moved** from the Jellyfin Medic repository to [Jellyfin Animated Posters](https://github.com/p1zzm1ssile/Jellyfin-animated-posters). It keeps its name and ID, so servers that have it keep their posters and settings. Add the new repository's catalogue in Jellyfin to get this version and the ones after it.

### Added
- **A warning about low-end devices** on the settings page and in the README: animated posters for a whole library aren't recommended on Fire TV sticks, smart TVs and other low-end devices, while animated library covers are fine.

## [1.3.1] – 2026-10-18

### Added
- **Time left.** While posters or covers are being made, the progress line says roughly how long the rest will take, once one has been made to time.

### Fixed
- **Put back the original posters** carries on to the end on the server. Before, reloading or leaving the page, or a reverse proxy giving up waiting on a big library, stopped it partway and left the rest of the animated posters in place. The page now shows how far it has got, and one title that can't be put back no longer stops the others.

## [1.3.0] – 2026-10-17

### Added
- **Your own text on a cover or poster.** Under **Your own text and moments**, choose a library or a title and type the text to show instead of its name.
- **Covers for IPTV libraries.** A library's cover can take its random moments from another library, so an IPTV library of streams can get a cover cut from your films library and still show its own name, or any text you like. It gets a cover even when it's unticked under **Libraries**.
- **Pick the films and the moments.** Pick up to six films or series for a library cover, or up to six moments of a film for its poster, and slide each one to where it should start, with a still of that frame to see what you'll get. A moment can stay random, and a series gives a moment from a random episode.
- **Ten fonts**: Bodoni Moda, Playfair Display, Cinzel, Cormorant Garamond, Abril Fatface, Bebas Neue, Anton, Oswald, Montserrat and Lobster. All are free fonts under the SIL Open Font License, and they travel inside the plugin.
- **Text size** from 60% to 200% of the size that fits the title, and **text position** at the top, middle or bottom.
- **Shadow on or off**: the shadow under the letters and the darkened band behind them can each be turned off.
- **Fades**: through black between moments, and out at the end (and in at the start, so the loop starts again from black), with how long each fade takes.
- **Preview it** next to a library's or title's own text and moments, then **Use this one**.

Posters and covers each have their own font, text and fade settings. Ones already made keep their old look until they're made again.

### Fixed
- Medic Posters is back in this repository and the catalogue, so servers that have it get updates again.

## [1.2.0] – 2026-10-17

### Added
- **Leave libraries out.** Every library is ticked; untick one, such as an IPTV library, and nothing in it gets a poster and it gets no cover. Libraries added later are included. The libraries chosen in 1.0 and 1.1 are kept: the ones not chosen show unticked.
- **How much space they'll take.** The page says how much the animated posters and covers use now, and for each kind how many are left to make and roughly what they'll come to, and what making them all again would. It works the size out from the settings on screen, so it changes as you change them, and from the ones made so far.
- **Posters and library covers on their own.** **Make posters now** and **Make library covers now**, and **Make all posters again** and **Make all covers again**, each do only their own kind. The nightly task still does both, covers only when **Make library covers each night too** is on.
- **One at a time.** Pick a film or series, or a library, for the preview, then **Use this one** to put that preview on it.

### Changed
- **Library covers have their own settings**: moments, how long each plays, frames per second, colours, the name and the frame. They start at the defaults, so if you changed the poster settings in 1.1, set the cover ones to match.

### Fixed
- **The preview uses the settings on screen.** It used the saved ones, so a change didn't show until it was saved.

## [1.1.0] – 2026-10-17

### Added
- **Every library with videos in it, not only films.** TV, home video, music video and mixed libraries are offered too. A series gets a poster cut from moments of a few of its episodes, and home videos and music videos get one like a film.
- **Animated library covers.** Each library gets a wide 16:9 cover, the shape of Jellyfin's library cards, cut from moments of a few random things in it, with the library's name on it, like the Library Cover Maker's covers. It's a GIF too, so it stays animated on the home screen. Turn it off, or pick its size (320 × 180 up to 640 × 360), under **Library covers**. **Put back** and **Put back the original posters** bring back a library's own picture as well.
- **Preview a library cover** next to **Preview a poster**.

### Changed
- Streams (such as IPTV films added as .strm files) still get no poster: cutting moments from one opens several connections to the provider at once, which many providers don't allow. They're listed with the reason, as before.

## [1.0.0] – 2026-10-17

### Added
- **Animated posters for your films.** Each film gets a short animated poster cut from a few moments of the film (15% to 75% of the way through, past the opening titles and before the credits), with its title in capitals in Bodoni Moda and a rounded white frame, like the Library Cover Maker's library covers.
- **They stay animated in the apps.** Posters are GIFs because Jellyfin never resizes a GIF: other formats are turned into a still picture before an app sees them. They move in the Jellyfin website and Jellyfin Desktop, and in apps that can play a GIF poster.
- **Your own posters are kept.** Nothing in your media folders is changed or deleted. Medic Posters keeps its posters in its own folder and remembers each film's own poster. **Put back** on any poster, or **Put back the original posters** for all of them, brings them back.
- **New films get one each night** from the **Make animated posters** scheduled task (4 am to begin with; Jellyfin Medic can move it into your quiet hours). A poster changed by hand, or by a metadata refresh that replaces images, is left alone. **Make them all again** redoes every film, those included.
- **A preview** of a random film with the current settings, without changing the film, with its file size.
- **Settings** for which film libraries, the size (160 × 240 up to 300 × 450), how many moments and how long each plays, frames per second and the number of colours (all of which change the file size), and whether to draw the title and the frame.
- **HDR films** are converted to normal colour first, so their posters aren't washed out.
- **Films it can't make a poster for** (streams, disc folders, missing files, or files FFmpeg can't read) are listed with the reason.

Thanks @camarigor for the idea of animated posters as a Jellyfin plugin.
