OpenAudible Book Organizer, server edition, for Windows
=======================================================

As a service it is already running: open http://127.0.0.1:5123 in a browser on this computer, or use
"Open Book Organizer" in the Start menu. Without the service, "Start Book Organizer" in the Start
menu runs it for as long as its window is open. To add or remove the service, run the setup again.

"book-organizer help" in a new command prompt lists the commands.


Let the service reach your audiobooks
-------------------------------------
The service has an account of its own, "NT SERVICE\BookOrganizer", which cannot see into your user
folder. In a command prompt opened as administrator, with your own folders:

    icacls "C:\Users\me\OpenAudible" /grant "NT SERVICE\BookOrganizer:(OI)(CI)RX"
    icacls "D:\Audiobooks" /grant "NT SERVICE\BookOrganizer:(OI)(CI)M"

The first is the folder OpenAudible saves in, with the export, which it only reads. The second is
the library it sorts into.

For a library on a network drive, run the service as yourself instead, as Windows does not let its
own account in there:
  1. icacls "C:\ProgramData\Book Organizer" /grant "%USERNAME%:(OI)(CI)M"
  2. In "Services", open OpenAudible Book Organizer, Log On, This account, and fill in your own.
  3. Restart the service, and write the folder as \\server\share\Audiobooks: a drive letter such as
     Z: only exists for the person who made it.


Open the page from other computers
----------------------------------
By default only this computer can. Set an address and a password (the user name is "admin"), in a
command prompt opened as administrator:

    reg add HKLM\SYSTEM\CurrentControlSet\Services\BookOrganizer /v Environment /t REG_MULTI_SZ /d "ASPNETCORE_URLS=http://0.0.0.0:5123\0OABO_PASSWORD=choose-a-long-one"
    net stop BookOrganizer
    net start BookOrganizer

and allow TCP port 5123 in Windows Firewall. Other people with an account on this computer can read
a password set this way, so do not use one you use elsewhere.


Update or remove it
-------------------
Run a newer setup to update; everything stays as it was. Remove it in Settings, Apps. Settings and
history stay in C:\ProgramData\Book Organizer unless you tick "Settings and history". Your
audiobooks, in both folders, are never touched.
