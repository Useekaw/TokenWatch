# Use your own icons

TokenWatch ships no logos of the tools. It shows the letters `Cl`, `Cx`, and `Cp` instead. To use your own icons:

1. Open **Settings**, select **Display**, and choose **Open folder**. TokenWatch creates the folder `%APPDATA%\TokenWatch\icons`.
2. Put files named `claude`, `codex`, and `copilot` with the extension `.svg` or `.png` into the folder.
3. Restart TokenWatch.

The files have these limits:

- An SVG needs a `viewBox` and filled `path` elements, like the files from [Simple Icons](https://simpleicons.org). An SVG is at most 256 KB.
- A PNG is at most 1 MB.

**Icon colours**, under **Display** in **Settings**, chooses between one colour, the text colour, and the colours of the file. The text colour is the default.

- In an SVG, TokenWatch reads `fill` as an attribute or a style, also when a `<g>` element passes it down. The value is `#rgb`, `#rrggbb`, `rgb()`, or a colour name.
- A path without its own colour, with `currentColor`, or with a gradient takes the text colour.
- In one colour, a PNG becomes a silhouette.

The trademark guidelines of the owner of a logo decide whether you may use the logo.
