export type IconName = 'find' | 'launch' | 'page' | 'steam' | 'favourite' | 'update';
export type Feature = { icon: IconName; name: string; text: string };

export const features: Feature[] = [
  { icon: 'find', name: 'Finds your games', text: 'Looks through your PC for games from Steam, Epic Games, Riot Games and plain folders. Anything it misses, you add by hand.' },
  { icon: 'launch', name: 'Starts them where they belong', text: 'Every game opens through its own launcher. Steam games you have not installed yet are installed from here.' },
  { icon: 'page', name: 'Gives every game a page', text: 'Artwork, release date, price, reviews, screenshots, trailers, and how long the game takes to finish.' },
  { icon: 'steam', name: 'Connects to Steam', text: 'Scan a QR code with your phone. The games you own join your library, along with your achievements.' },
  { icon: 'favourite', name: 'Keeps favourites on top', text: 'Right-click a game to mark it. Search by name, or list what is short, new, large or not installed.' },
  { icon: 'update', name: 'Updates itself', text: 'Install it once. New versions arrive on their own.' },
];

export const measurements = [
  { name: 'Memory with 325 games', value: '28 MB' },
  { name: 'Memory in the tray', value: '2.5 MB' },
  { name: 'Processor at rest, share of one core', value: '0.04 %' },
  { name: 'Ads, shops, news and telemetry', value: 'None' },
];

export const sources = [
  { name: 'Steam', how: 'Found automatically. Connect your account to add the games you own but have not installed.' },
  { name: 'Epic Games', how: 'Found automatically.' },
  { name: 'Riot Games', how: 'Found automatically, League of Legends and VALORANT for example.' },
  { name: 'GOG, Ubisoft, EA and others', how: 'Many are found by their folders. A search made for each launcher is planned.' },
  { name: 'Everything else', how: 'Add any program by hand.' },
];

export const questions = [
  { question: 'Which launchers does Sundown work with?', answer: 'Steam, Epic Games and Riot Games have a search of their own. Games from other launchers, such as GOG, Ubisoft or EA, are often found by their folders, and you can add any other program by hand.' },
  { question: 'Is Sundown free?', answer: 'Yes. It is free and open source under the MIT license, with no ads, no shop and no paid version.' },
  { question: 'Do I need an account?', answer: 'No. Sundown finds the games on your PC without one. If you connect Steam with a QR code, it also adds the games you own but have not installed, and shows your achievements.' },
  { question: 'Does it replace Steam or the Epic Games Launcher?', answer: 'No, it works alongside them. Sundown starts each game through the launcher it belongs to, so you keep those installed.' },
  { question: 'Is Sundown an alternative to Playnite?', answer: 'For a quick, quiet library that looks after itself, yes. Playnite is the better choice if you want plugins, emulators or themes made by others: Sundown has none of these.' },
  { question: 'Does Sundown collect data about me?', answer: 'There is no telemetry. The app goes online for game data and updates and for nothing else, and your library stays in a file on your PC.' },
  { question: 'Does it run on Windows 11, macOS or Linux?', answer: 'It runs on Windows 10 and Windows 11, 64-bit. There is no version for macOS or Linux.' },
  { question: 'What happened to Codec?', answer: 'Codec is the old name of Sundown. It is the same app, and an installed Codec updates itself.' },
];
