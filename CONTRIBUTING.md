# Contributing

Bug reports, ideas, corrections to the guides and code are all welcome.

## Report a bug

[Open an issue](https://github.com/orbitalteapot/OpenAudible-BookOrganizer/issues) and say:

- the version, which is at the bottom of the sidebar, or printed by `book-organizer version`
- your system, and which edition you use: desktop app, server or Docker
- what you did, what happened, and what you expected
- the exact message, if there was one

[Troubleshooting](docs/troubleshooting.md) may already have the answer, and says
[where the log is](docs/troubleshooting.md#where-the-log-is).

If a book went to the wrong place, add its row from the export, or make up one like it. The row says what books you own, so
leave out what you would rather not share. Never post a password or a webhook address.

## Suggest something

Open an issue and describe what you are trying to do, not only the change you have in mind. That often leads to a
simpler answer.

## Change the code

1. For anything larger than a small fix, open an issue first, so that you do not work for nothing.
2. The [development guide](docs/development.md) says how to build, run and test, and how to make a demo library so that
   you do not need your own books.
3. Add a test for what you change, and run the tests.
4. Open a pull request against `main`. Say what it changes for the people who use the organizer.

A few rules hold for every change:

- **Never put a person's files at risk.** The source folder is only read. A file in the library is replaced or moved only
  when it is provably that book's copy. When in doubt, leave the file and say so.
- **A sort starts only when its condition is met,** never because a setting was changed.
- **All editions stay equal.** People run this as a desktop app, installed directly on a server, and in Docker. A message or
  a guide should not assume one of them.
- **Write for people, not developers.** Messages and guides are in plain American English, and say what to do next.
- **Change the guides along with the code.** They are in `docs`.
- **No real libraries.** Tests, pictures and examples use made-up or public domain books.

## License

The project is under the [GNU General Public License, version 3](LICENSE). What you contribute is under the same license.
