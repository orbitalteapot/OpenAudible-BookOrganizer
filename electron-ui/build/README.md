# Installer resources

electron-builder reads this folder when it packages the app.

| File | Used for |
|---|---|
| `icon.ico` | Windows app and installer |
| `icon.icns` | macOS app and disk image |
| `icons/` | Linux app menus, 16 to 512 pixels |
| `icon.png` | The 1024 pixel original, for anywhere else an icon is needed |
| `installer.nsh` | Extra steps when the Windows app is uninstalled |
| `rpm-after-remove.tpl` | What the `.rpm` does when it is removed, but not when a newer one replaces it |

The icons are drawn from `src/brand/mark.mjs`. To change them, edit the mark or the colors in
`scripts/make-icons.js`, run `npm run icons`, and commit the files it writes.
