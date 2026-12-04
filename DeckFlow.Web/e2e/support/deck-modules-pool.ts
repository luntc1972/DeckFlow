function numberedCards(name: string, count: number): string[] {
  return Array.from({ length: count }, (_, index) =>
    `1 ${name} ${String(index + 1).padStart(2, '0')}`);
}

export function buildPoolDeckText(options?: { includeO6Duplicate?: boolean }): string {
  const sideboard = [...numberedCards('Beta Card', 9), ...numberedCards('Beta Land', 10)];
  if (options?.includeO6Duplicate) {
    sideboard.push('1 Core Card 01');
  }

  return [
    'Commander',
    '1 Pool Commander',
    '',
    'Deck',
    ...numberedCards('Core Card', 80),
    ...numberedCards('Alpha Card', 9),
    ...numberedCards('Alpha Land', 10),
    '',
    'Sideboard',
    ...sideboard,
  ].join('\n');
}
