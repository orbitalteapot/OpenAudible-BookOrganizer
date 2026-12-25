OpenAudible Book Organizer, server edition, for macOS
=====================================================

Open Terminal and run
    book-organizer serve --data ~/.local/share/book-organizer
then open http://127.0.0.1:5123 in a browser. "book-organizer help" lists the other commands.


Keep it running in the background, starting when you sign in
------------------------------------------------------------
    mkdir -p ~/Library/LaunchAgents
    cp /usr/local/lib/book-organizer/com.openaudible.bookorganizer.server.plist ~/Library/LaunchAgents/
    launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist

macOS may ask whether it may use the folders your books are in, or an external drive: allow it.

Restart it, for example after an update:
    launchctl kickstart -k gui/$(id -u)/com.openaudible.bookorganizer.server
Stop it for good:
    launchctl bootout gui/$(id -u)/com.openaudible.bookorganizer.server
    rm ~/Library/LaunchAgents/com.openaudible.bookorganizer.server.plist


Update it
---------
Install a newer .pkg over it and restart it as shown above, or let this do both:
    curl -fsSL https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.sh | sh


Remove it
---------
    sudo /usr/local/lib/book-organizer/uninstall.sh
Settings and history stay in ~/.local/share/book-organizer, for you to delete if you want. Your
audiobooks are never touched.
