OpenAudible Book Organizer {{VERSION}} - portable version
=========================================================

The web page and the command line in one program. Nothing to install: .NET is built in, and the
only files it writes are the ones you ask for. Keep the wwwroot folder beside the program; it holds
the web page.

On Windows, write book-organizer.exe where this file says ./book-organizer


Open the web page
-----------------

    ./book-organizer serve --data settings

then open http://127.0.0.1:5123 in a browser. "--data" names the folder your choices and the history
are kept in; without it they are forgotten when the program stops. Ctrl+C stops it.

Only this computer can reach the page. To open it from others on your network, set a password in
the OABO_PASSWORD environment variable (the user name is "admin") and add

    --host 0.0.0.0


Sort from the command line
--------------------------

    ./book-organizer preview --csv books.csv --source Downloads --destination Library
    ./book-organizer sort    --csv books.csv --source Downloads --destination Library --new-library

"preview" lists what a sort would do and changes nothing. "--new-library" is for the first sort into
a folder; leave it out of scheduled jobs, so that an unplugged drive is reported instead of a second
library being started in its place. "./book-organizer help sort" lists every option.


If it does not start
--------------------

macOS    "cannot be opened": the program is not signed. Run this once, in this folder:
             xattr -dr com.apple.quarantine .
Windows  "Windows protected your PC": choose More info, then Run anyway.
Linux    "Couldn't find a valid ICU package": install your distribution's ICU library, for example
             sudo apt install libicu-dev
         Alpine and other musl-based systems are not supported; use the Docker image there.


Update, or install it instead
-----------------------------

To update, unpack a newer archive and use it in place of this folder. If the folder you named after
"--data" is in here, move it to the new one first: it holds everything you chose. Whether there is a
newer version: ./book-organizer update

The same program also comes with installers, which put it on the PATH and can keep it running in the
background: a setup for Windows, a .pkg for macOS, a .deb and .rpm for Linux, and install.sh for the
last two. All of them are on the page below, under Releases.


Documentation, updates and source code (GPL-3.0, see LICENSE):
https://github.com/orbitalteapot/OpenAudible-BookOrganizer
