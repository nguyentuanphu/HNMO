/** Players count a world's servers from 1, as in the game's server list (describeServerChoice in main.ts). */
export function serverNumber(id: number): number {
  return (id % 20) + 1;
}

/** A server's name for a visitor: the host's own, or its number when it still has the name of a new server ("Server 0"). */
export function websiteServerName(id: number, name: string | null | undefined, language: 'en' | 'vi'): string {
  const own = name?.trim();
  if (own && own !== `Server ${id}`) return own;
  return `${language === 'vi' ? 'Máy chủ' : 'Server'} ${serverNumber(id)}`;
}
