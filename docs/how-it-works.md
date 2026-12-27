# How it works

What the organizer does with your files, how it names folders, and what it leaves alone. You do not need this to use it.
It is here for when you want to know why a book went where it did.

- [What a sort does with each book](#what-a-sort-does-with-each-book)
- [Finding the files](#finding-the-files)
- [Folder layouts](#folder-layouts)
- [Names](#names)
- [When a book counts as changed](#when-a-book-counts-as-changed)
- [If you change files in the library yourself](#if-you-change-files-in-the-library-yourself)
- [When books move](#when-books-move)
- [Covers and details files](#covers-and-details-files)
- [The organizer's own files](#the-organizers-own-files)
- [Limits](#limits)

## What a sort does with each book

A sort goes through the books in your export. For each one, it looks for the file in the **source folder** (where
OpenAudible keeps your books) and works out where it belongs in the **destination folder** (your sorted library).

<picture><source media="(prefers-color-scheme: dark)" srcset="images/how-a-sort-decides-dark.svg">
  <img src="images/how-a-sort-decides-light.svg" width="830" alt="How a sort decides, for each book in the export. No file in the source folder: not found. No copy in the destination: new, and copied. The file changed since it was copied: updated, copied again. It belongs in another folder now: moved, not copied again. Otherwise it is up to date and left as it is. The source folder and the export are only read, never changed.">
</picture>

| Result | Meaning |
| --- | --- |
| **New** | Copied into the library for the first time |
| **Updated** | The download has changed, so the copy was replaced. Also when a cover, a PDF or a details file was added. |
| **Moved** | Moved to another folder, or given another name, inside the library |
| **Up to date** | Nothing to do |
| **Not found** | In your export, but its audio file is not in the source folder. Usually it is not downloaded yet. **Not found** below the result lists these books. |
| **Failed** | Could not be copied. **Problems** says why. |

Each book gets one result, so the numbers add up to the number of books. A book that was both moved and updated counts as
**Updated**.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/finished-dark.png">
  <img src="images/finished-light.png" alt="A finished sort: 9 new, 1 updated, 0 moved, 31 up to date, 5 not found and 0 failed. Below it, Not found (5) opens the list of those books.">
</picture>

**Preview** goes through the same steps and writes nothing. It cannot tell beforehand that a disk will fill up or that a
folder will refuse to be written.

### What it promises

- **The source folder and the export are only read.** Nothing there is moved, renamed, changed or deleted.
- **A copy is finished before it gets its name.** It is written beside the old one, saved to the disk, and then takes its
  place. If you cancel, or the power goes, the old copy is still whole.
- **A file in your library is replaced or moved only when it is provably that book's own copy,** as put there by the
  organizer. Everything else is left alone.
- **It never deletes your books.** A book that has left your export or your source folder stays in the library.

## Finding the files

The export can be a CSV or a JSON file. The organizer goes by what is in it, not by its name.

For each book, it looks for the file under the names and paths in the export: **File name**, **File Paths**, and the
**M4B**, **MP3** and **PDF** columns. Books that OpenAudible keeps in subfolders are found by the path in those columns. A
path from another computer is no problem: of `/data/books/Conan Doyle/Scarlet.m4b`, it looks for `Conan Doyle/Scarlet.m4b`
in your source folder, and then for the bare file name. It does not search subfolders for a book that the export does not
place there. The file itself has to be there: a symbolic link to a file somewhere else is not copied, and that book counts
as **Failed**.

It copies one audio file per book, in the format `.m4b`, `.mp3` or `.m4a`, and the companion PDF if there is one. A file that
is still empty is not taken for a book. A file that changes while it is copied is not kept, and is copied again at the next
sort.

A book that is listed twice in the export is treated as one book.

## Folder layouts

Choose one on the Sort page. Each shows one of your own books as an example.

<picture><source media="(prefers-color-scheme: dark)" srcset="images/folder-layouts-dark.svg">
  <img src="images/folder-layouts-light.svg" width="830" alt="The four layouts for the same book. Book number: Arthur Conan Doyle, Sherlock Holmes, Book 1. Number and title: Book 1 - A Study in Scarlet. Series and title: Sherlock Holmes, A Study in Scarlet. Author and title: Arthur Conan Doyle, A Study in Scarlet. A book outside a series always goes in Author/Title.">
</picture>

| Layout | A book in a series | In settings files and commands |
| --- | --- | --- |
| **Book number** | `Author/Series/Book 1/` | `bookNumber` |
| **Number and title** | `Author/Series/Book 1 - Title/` | `bookNumberTitle` |
| **Series and title** | `Author/Series/Title/` | `seriesTitle` |
| **Author and title** | `Author/Title/` | `authorTitle` |

- A book outside a series always goes in `Author/Title/`.
- A series book without a number goes in `Author/Series/Title/`, except in **Author and title**, which has no series
  folders.
- The file is named after the book, such as `A Study in Scarlet.m4b`.

You can switch at any time. The next sort moves the books, and switching back moves them back. Preview shows the moves
first.

## Names

**Titles.** The **Short Title** from the export is used, or the **Title** when there is none.

**Authors.** All authors are in the folder name, separated by commas. People marked as translator, editor, illustrator,
introduction and the like are left out. A book without an author goes under `Unknown`.

**Spellings.** "J.K. Example" and "JK Example" are one author and share a folder: the one that is there already. In the
same way, a series keeps its folder when its name gains or loses a "The" at the start, or "Series", "Saga" or "Cycle" at
the end. Vowel signs, as in Hindi or Tamil, and a `+` or `#` after a letter do count: C, C++ and C# are three names.

**Series numbers.** `2.5` becomes `Book 2.5`, `.5` becomes `Book 0.5`, and a volume with several books keeps its range,
such as `Book 1-3`.

**Characters.** Windows does not allow `< > : " / \ | ? *` in names, so they are left out on every system. Your library
can then move between computers. Very long names are cut at 200 characters, or sooner for scripts that take more room.

**Two books with the same name.**

- When two books share a short title, their full titles are used if those differ.
- When everything is the same, or two books in a series have the same number, the second gets a folder ending in ` (2)`.
  It loses that again once no other book needs the name, unless there are other files in its folder or in the one without
  the ` (2)`: yours, or those of a player, such as the `metadata.json` of Audiobookshelf.
- A single book that is named like a series by the same author gets the ` (2)`, so it never lies among the series'
  folders.

Otherwise a book keeps the folder it was given, whatever order the export is in next time.

## When a book counts as changed

OpenAudible may download a book again, for example after a new edition. The organizer compares the file in the source
folder with the copy in your library:

| Update check | What it compares |
| --- | --- |
| **Quick** | The size, and samples from the start, the middle and the end of the file. This is the normal one. |
| **Verify contents** | Every byte of both files. It is slow, and finds the rare change that Quick misses. |

If they differ, and the copy is still exactly what the organizer put there, it is replaced. The older copy is then gone,
so keep it somewhere else if you want both.

## If you change files in the library yourself

**Files you add** are left alone: notes, playlists, or audiobooks from elsewhere. A folder of your own inside a book's
folder, such as `Extras`, is fine too. Your files stay where they are when the book moves. If the book later comes back to a
folder where you keep audio of your own, it gets a ` (2)`. A folder that has something in it is never removed.

**If you change an audiobook in the library,** for example its tags, the organizer no longer sees its own copy there.
Yours is never overwritten. But at the next sort, a fresh copy from the source folder goes in a folder beside it, ending
in ` (2)`, and **Problems** names the book. Its PDF, cover and details file move there too. If you do not need yours,
delete it. There is no setting to keep only the changed one, so it is best to change tags before the book is sorted, or in
a copy outside the library.

A small change in the middle of a file can go unseen by **Quick**. The file then stays as it is, also when a new
download arrives. That book then counts as **Failed**, with a message that names your file.

Version 3 kept less of a record. In a library it sorted, or one whose record was deleted, such a small change may not be
noticed. So the first time a new download replaces a file there, the older one is kept beside it, as in
`A Study in Scarlet.m4b.previous`, and **Problems** names it. Players pass over it. Delete it if you did not change it. After
a sort with **Verify contents**, the organizer knows its own copies, and keeps none that you did not change.

**A PDF, cover or details file you changed** is left as it is.

**If you move or rename a book in the library,** the next sort does not find it in its folder, and copies it again. Yours
stays where you put it, unless you gave its folder a name the organizer could have chosen itself, such as the book's title.
Then, as long as the file is the same as the download, the sort takes it for its own and moves it back.

**If you delete a book from the library,** the next sort copies it again, as long as it is in the export and in the source
folder.

## When books move

A book moves to a new folder, inside the library, when its author, series, number or title has changed in the export, when
it no longer needs its ` (2)`, or when you choose another layout. Everything the organizer put in its folder moves with
it. Nothing is copied again, unless a folder is on another disk. If two books swap numbers, one has a ` (2)` until the
next sort.

Folders this leaves empty are removed. After a crash or a power cut some can stay; you can delete them. A folder in which
a NAS or Windows keeps something of its own, such as `@eaDir` or `Thumbs.db`, stays too.

If a crash or a power cut stops a sort that was moving books, sort once more before you choose another layout. Otherwise a
cover, a details file or an older format of a book that was just being moved can stay in the folder it was moving to.

A file that is not provably the book's stays behind, and **Problems** names it. If the book's audio or PDF cannot be read,
the whole book stays where it is until a later sort can read it.

### Libraries sorted by version 3

The first sort with version 4 may move a few books:

- **Books by one author that share a short title** now get their full titles, instead of `(2)` and `(3)`.
- **Series numbers** such as `.5`, `1,5` or `1 - 3` are now read as meant: `Book 0.5`, `Book 1.5` and `Book 1-3`.
- **Books straight in their author's folder,** where version 3.1.2 and older put those outside a series, get a folder of
  their own. Contents are compared first, so a file that differs from your download stays where it is and is named under
  **Problems**. If it is an old copy, delete it.
- **Books with the same series number,** which version 3.1.2 and older put in one folder, get a folder each. If a copy of a
  book is still in another book's folder, **Problems** names it. Delete it only if you did not change it.
- **Names that differ only in vowel signs, or in a `+` or `#`,** as in Hindi, or C++ and C#, get folders of their own.
- **Folders ending in ` (2)`** lose that when no other book needs the name.

An automatic sort that you had set up in version 3 makes these moves too. Press **Preview** soon after updating to see
them first.

## Covers and details files

Both are off until you turn them on, on the Sort page.

**Copy cover pictures** puts the cover beside the audio file, under the same name, such as `A Study in Scarlet.jpg`. It
looks for `.jpg`, `.jpeg`, `.png` and `.webp` files next to the book, in a folder named `art`, `images` or `covers` in the
source folder, and in one beside the source folder. It does not download pictures.

**Write details files** puts a small file such as `A Study in Scarlet.opf` beside the audio file. It holds what your export
says about the book: title, author, narrator, series and number, description, and more. The format is OPF 2.0.

Trouble with one of these is only a warning; the book is still sorted. Turning them off later leaves the files that are
there.

## The organizer's own files

These are in the destination folder:

| File | What it is |
| --- | --- |
| `.openaudible-organizer` | The record: which book is in which folder, and what each file held. It is hidden on macOS and Linux, and visible on Windows. |
| `.openaudible-organizer.lock` | Keeps two sorts from working in the same library at once. If it is left behind, it does no harm. |
| `….oabo-partial` | A copy that is being made. One can be left after a crash or a power cut. The next copy of that book replaces it, and you can delete it when no sort is running. |

**Leave the record where it is.** With it, books keep their folders, and the folder of a book that has left your export is
never given to another. If you delete it:

- Automatic sorts stop until you press **Start sorting** and confirm.
- That sort finds the books by their contents and writes a new record. It does not copy them again.
- What is lost is which folders belong to books no longer in your export, and proof of which files you have not changed.

If the record is damaged, it is kept under another name and written anew, and **Problems** says so.

If the file is gone because the drive is not connected, the library is not there either. This is why **Start sorting** asks
first, and why [automatic sorts wait](automation.md#unplugged-drives-and-missing-shares).

Your settings and the history are not in the library. The [install guide](install.md#where-your-settings-are) says where
they are.

## Limits

- **It only knows your export.** Export again after buying books. It cannot tell you about books you do not own.
- **It copies, so you need room for a second library.** Preview says how much a sort will copy.
- **The destination cannot be the source folder or a folder inside it.**
- **JSON exports** are read by the same field names as the CSV, but could not be tested with a JSON file from OpenAudible
  itself. If yours is not read well, use CSV and please
  [report it](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/issues).
- **If a cover changes its type,** say from `.jpg` to `.png`, the old picture stays beside the new one.
- **If a book is downloaded in another format,** say `.m4b` after `.mp3`, the older file stays beside the new one, and
  **Problems** names it once. Delete it if you do not want both.
- **It does not write tags** into your audio files, convert them, or split them into chapters.
