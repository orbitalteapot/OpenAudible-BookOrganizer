/**
 * The books of the demo library. Every work is in the public domain, first published before 1930 by an
 * author who died before 1955, and stands where its series has it. The recordings are made up: the
 * narrators and the publisher are nobody, the numbers start with "DEMO", and there are no ratings, so that
 * no picture says anything about a recording that exists.
 *
 * Series have gaps on purpose, for the shelves that show them. Anne's fourth book has to be one: it was
 * written in 1936. Sherlock Holmes is numbered in the order the books came out.
 */

const NARRATORS = {
  nell: 'Nell Lanternwood',
  barnaby: 'Barnaby Quillfeather',
  odette: 'Odette Marrowby',
  cyril: 'Cyril Thistlewick',
  ingrid: 'Ingrid Vellumsen',
  tobias: 'Tobias Inkwhistle',
};

/** @param own `[number, title, length, narrator, description, extra]` for each book of the series. */
const series = (name, author, genre, own) =>
  own.map(([number, title, duration, narrator, description, extra]) => ({
    title, author, genre, duration, description, narrator: NARRATORS[narrator], series: name, number, language: 'english', ...extra,
  }));

const single = (title, author, genre, duration, narrator, description, extra) => ({
  title, author, genre, duration, description, narrator: NARRATORS[narrator], series: null, number: null, language: 'english', ...extra,
});

// `missing` books are in the export without a file, as one not downloaded yet is. `cover: false` leaves
// the cover to the app, which binds the book in cloth.
const MISSING = { missing: true };
const NO_COVER = { cover: false };

const BOOKS = [
  ...series('Sherlock Holmes', 'Arthur Conan Doyle', 'Mystery', [
    [1, 'A Study in Scarlet', '4:38', 'cyril', 'An army doctor looking for cheap rooms agrees to share them with a man who can read a life story off a muddy boot. Their first case together opens with a body in an empty house, not a scratch on it, and one word written on the wall in blood.'],
    [2, 'The Sign of the Four', '4:33', 'cyril', 'A pearl arrives by post every year, with no word of who sends it. When a letter finally asks to meet, Holmes and Watson follow the trail from a locked attic to a midnight chase down the Thames.'],
    [3, 'The Adventures of Sherlock Holmes', '11:20', 'cyril', 'Twelve cases from Baker Street, among them a photograph a king would rather not see again, a club for men with red hair, and a goose that swallowed something it should not have.'],
    [5, 'The Hound of the Baskervilles', '6:24', 'cyril', 'Something has been heard on the moor at night, and Sir Charles Baskerville is dead without a mark on him. Beside his body were the footprints of a gigantic hound. Holmes sends Watson ahead to Devon, and keeps his own whereabouts to himself.', { pdf: true }],
    [6, 'The Return of Sherlock Holmes', '12:02', 'cyril', 'Three years after the falls at Reichenbach, an old bookseller calls on Dr. Watson with an armful of volumes, and a surprise. Thirteen cases follow, from an empty house to a second stain.'],
    [9, 'The Case-Book of Sherlock Holmes', '8:45', 'cyril', 'The last twelve cases, two of them told by Holmes himself, who finds that writing them down is harder than Watson made it look.', MISSING],
  ]),
  ...series('Oz', 'L. Frank Baum', "Children's", [
    [1, 'The Wonderful Wizard of Oz', '4:12', 'nell', 'A cyclone sets a farmhouse down in a country where the road is yellow, the witches come in both kinds, and the one person who can send you home would rather not be looked at too closely.', { pdf: true }],
    [2, 'The Marvelous Land of Oz', '4:44', 'nell', 'A boy called Tip builds a man out of wood with a pumpkin for a head, and a witch\u2019s powder brings it to life. It is the least surprising thing to happen to him on the road to the Emerald City.'],
    [3, 'Ozma of Oz', '4:29', 'nell', 'Washed overboard in a chicken coop, Dorothy comes ashore with a talking hen, finds a man of copper who has run down, and walks into the underground kingdom of the Nomes.'],
    [6, 'The Emerald City of Oz', '6:08', 'nell', 'Dorothy brings her aunt and uncle to live in Oz just as the Nome King starts digging a tunnel under the desert, with an army behind him.', { format: 'mp3' }],
  ]),
  ...series('Barsoom', 'Edgar Rice Burroughs', 'Science Fiction & Fantasy', [
    [1, 'A Princess of Mars', '7:12', 'barnaby', 'John Carter falls asleep in an Arizona cave and wakes on the dead sea bottom of Mars, where he can jump thirty feet, is nobody\u2019s idea of a guest, and has landed between two peoples at war.'],
    [2, 'The Gods of Mars', '8:58', 'barnaby', 'Ten years on, John Carter returns to Mars by way of its paradise, from which no one has ever come back. He soon learns why.'],
    [3, 'The Warlord of Mars', '6:11', 'barnaby', 'From the southern pole to the northern ice, John Carter follows the only people who know how to open the Temple of the Sun, where Dejah Thoris is shut in for a year.'],
    [4, 'Thuvia, Maid of Mars', '5:16', 'barnaby', 'A princess is carried off to a city whose bowmen are only thought into being, and the young prince blamed for it goes after her.'],
  ]),
  ...series('Anne of Green Gables', 'L. M. Montgomery', 'Classics', [
    [1, 'Anne of Green Gables', '11:02', 'odette', 'Marilla and Matthew Cuthbert sent to the orphanage for a boy to help on the farm. What gets off the train is a girl with red hair, a carpet bag and a great deal to say.'],
    [2, 'Anne of Avonlea', '9:48', 'odette', 'At sixteen Anne is the village teacher, with a class of old playmates, a society for improving Avonlea that paints a hall the wrong blue, and twins to help bring up.'],
    [3, 'Anne of the Island', '8:33', 'odette', 'Four years of college across the water, a house called Patty\u2019s Place, six proposals of marriage, and one answer that takes her far too long.'],
    [5, "Anne's House of Dreams", '8:29', 'odette', 'A little white house by a harbor, a lighthouse keeper with a book of his own life, and a neighbor whose beautiful face hides an old unhappiness.'],
  ]),
  ...series('Father Brown', 'G. K. Chesterton', 'Mystery', [
    [1, 'The Innocence of Father Brown', '8:31', 'tobias', 'A small priest with a large umbrella and a habit of dropping parcels is the last person anyone would ask to catch a thief. That is the thief\u2019s mistake.'],
    [2, 'The Wisdom of Father Brown', '7:46', 'tobias', 'Twelve more puzzles, from a Mr. Glass whom nobody has met to a purple wig, each solved by a man who has heard too many confessions to be surprised by anyone.'],
    [3, 'The Incredulity of Father Brown', '7:50', 'tobias', 'A curse, a dagger with wings, and a man gone from a room that nobody left. Everyone else is ready to believe in a miracle. The priest is the one who will not have it.'],
  ]),
  ...series('Ars\u00e8ne Lupin', 'Maurice Leblanc', 'Mystery', [
    [1, 'Ars\u00e8ne Lupin, Gentleman Burglar', '6:05', 'tobias', 'He leaves his card where the jewels were, and tells the court not to expect him at his trial. Nine stories of the politest thief in France.', { format: 'mp3' }],
    [3, 'The Hollow Needle', '6:52', 'tobias', 'A schoolboy with a gift for reasoning sets out after Lupin with one scrap of cipher, and finds that it was a secret of the kings of France.'],
  ]),
  ...series('The Forsyte Saga', 'John Galsworthy', 'Classics', [
    [1, 'The Man of Property', '12:22', 'ingrid', 'Soames Forsyte owns houses, pictures and shares, and thinks of his wife in much the same way. Then he hires an architect.', NO_COVER],
    [2, 'In Chancery', '10:41', 'ingrid', 'Two marriages come before the courts while a century ends, and the Forsytes, who dislike nothing so much as being talked about, are talked about.', NO_COVER],
    [3, 'To Let', '9:36', 'ingrid', 'Two cousins meet by chance in a gallery and fall in love, knowing nothing of the reason they must not.', NO_COVER],
  ]),
  ...series('Richard Hannay', 'John Buchan', 'Mystery', [
    [1, 'The Thirty-Nine Steps', '4:25', 'barnaby', 'Hannay is bored with London until a frightened stranger asks to hide in his flat, and is found dead in it. With the police behind him and spies ahead, he takes the train to Scotland.', NO_COVER],
    [2, 'Greenmantle', '11:05', 'barnaby', 'Three words on a half sheet of paper send four friends across a continent at war by different roads, to meet in Constantinople.', NO_COVER],
    [3, 'Mr Standfast', '13:40', 'barnaby', 'Called back from the front, Hannay has to play the pacifist to catch a spy he has met before, and failed to recognize.', { ...NO_COVER, ...MISSING }],
  ]),
  ...series('Professor Challenger', 'Arthur Conan Doyle', 'Science Fiction & Fantasy', [
    [1, 'The Lost World', '8:14', 'cyril', 'A young reporter asks for a dangerous assignment, and is given Professor Challenger, a man who throws journalists downstairs and says that there are dinosaurs in the Amazon.', NO_COVER],
    [2, 'The Poison Belt', '3:21', 'cyril', 'The Earth is about to drift through something it may not survive. Challenger invites his three old companions to a sealed room with a good view.', { ...NO_COVER, ...MISSING }],
  ]),

  single('Frankenstein', 'Mary Shelley', 'Classics', '8:07', 'ingrid', 'On a ship locked in Arctic ice, a dying man tells what he made, why he ran from it, and how it has followed him ever since.'),
  single('Dracula', 'Bram Stoker', 'Classics', '16:48', 'ingrid', 'A young solicitor travels to Transylvania to settle the sale of a house near London. The client is courteous, never seen by day, and will not hear of his guest going home.'),
  single('Pride and Prejudice', 'Jane Austen', 'Classics', '12:35', 'odette', 'Elizabeth Bennet is sure that she has understood Mr. Darcy within an evening of meeting him. It takes both of them a good deal longer than that.'),
  single('Jane Eyre', 'Charlotte Bront\u00eb', 'Classics', '19:22', 'odette', 'A governess with nothing but her own mind takes a post in a house where someone laughs at night behind a locked door.', NO_COVER),
  single('Moby-Dick', 'Herman Melville', 'Classics', '21:50', 'barnaby', 'Ishmael goes to sea to clear his head, and signs on with a captain who has lost a leg to a white whale and means to have it out with him.', MISSING),
  single('Treasure Island', 'Robert Louis Stevenson', 'Adventure', '7:18', 'barnaby', 'An old sailor dies at the Admiral Benbow and leaves a sea chest, a debt and a map. Half the crew hired to follow it once sailed with the man who drew it.', { pdf: true }),
  single('The Time Machine', 'H. G. Wells', 'Science Fiction & Fantasy', '3:34', 'tobias', 'A man arrives late to his own dinner party, limping and starved, having spent eight days in the year 802,701.'),
  single('The War of the Worlds', 'H. G. Wells', 'Science Fiction & Fantasy', '6:28', 'tobias', 'The first cylinder comes down on a common in Surrey, and people walk out after supper to look at it.'),
  single('The Picture of Dorian Gray', 'Oscar Wilde', 'Classics', '8:26', 'nell', 'A young man wishes that his portrait would grow old in his place. It does, and it keeps the rest of the account as well.'),
  single('The Secret Garden', 'Frances Hodgson Burnett', "Children's", '8:40', 'nell', 'A cross little girl in a house with a hundred locked rooms finds a key in the earth, and then a door under the ivy.', { pdf: true }),
  single('The Wind in the Willows', 'Kenneth Grahame', "Children's", '6:33', 'nell', 'Mole gives up on his spring cleaning, meets the Water Rat and the river on the same morning, and later has to be patient with a Toad who has discovered motor cars.'),
  single('Twenty Thousand Leagues Under the Seas', 'Jules Verne', 'Adventure', '14:55', 'ingrid', 'Three men sent to hunt a sea monster are taken aboard it. Its captain has a library of twelve thousand books, an organ, and no intention of letting them leave.', { format: 'mp3' }),
  single('The Call of the Wild', 'Jack London', 'Adventure', '3:26', 'barnaby', 'Buck is stolen from a sunny ranch and sold to pull sleds in the Klondike, where something older than he is begins to answer.', NO_COVER),
  single('The Blue Castle', 'L. M. Montgomery', 'Classics', '7:22', 'odette', 'At twenty-nine, Valancy Stirling is told that she has a year to live, and starts saying what she thinks.', NO_COVER),
  single('Die Verwandlung', 'Franz Kafka', 'Classics', '2:07', 'ingrid', 'Gregor Samsa erwacht eines Morgens aus unruhigen Tr\u00e4umen und findet sich in ein Ungeziefer verwandelt. Seine erste Sorge ist, dass er den Zug verpasst hat.', { ...NO_COVER, ...MISSING, language: 'german' }),
];

/**
 * The order the books were bought in, the latest first, which is what "Date bought" shows. Mixed, so the
 * first rows of the library are not one series after the other.
 */
const LATEST = [
  'The Hound of the Baskervilles', 'The Wind in the Willows', 'The Gods of Mars', 'The Man of Property', 'Anne of Green Gables', 'The Time Machine',
  'Ozma of Oz', 'Greenmantle', 'Dracula', 'The Secret Garden', 'The Innocence of Father Brown', 'Twenty Thousand Leagues Under the Seas',
  'Moby-Dick', 'The Hollow Needle', 'The Lost World', 'The Wonderful Wizard of Oz', 'Frankenstein', "Anne's House of Dreams",
];

const DAY = 24 * 60 * 60 * 1000;
const isoDate = (time) => new Date(time).toISOString().slice(0, 10);

const rank = ({ title }, index) => (LATEST.includes(title) ? LATEST.indexOf(title) : LATEST.length + index);
const inOrderBought = [...BOOKS].sort((a, b) => rank(a, BOOKS.indexOf(a)) - rank(b, BOOKS.indexOf(b)));

/** The books with what follows from their place in the list: file name, ASIN and dates. */
module.exports = BOOKS.map((book, index) => {
  const { missing = false, cover = true, pdf = false, format = 'm4b' } = book;
  const bought = Date.UTC(2026, 10, 28) - inOrderBought.indexOf(book) * 17 * DAY;
  return {
    ...book,
    missing,
    cover,
    pdf,
    format,
    asin: `DEMO${String(index + 1).padStart(6, '0')}`,
    // What Windows allows in a name, which is what OpenAudible keeps to on every system.
    fileName: book.title.replace(/[<>:"/\\|?*]/g, ''),
    purchased: isoDate(bought),
    released: isoDate(bought - (40 + ((index * 53) % 400)) * DAY),
    publisher: 'Demo Recordings',
  };
});
