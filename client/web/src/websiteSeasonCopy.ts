export type WebsiteLanguage = "en" | "vi";
export type WebsiteSeasonKey = "s6" | "s9" | "classic" | "arena";

export const arenaCopy: Record<WebsiteLanguage, Record<string, string>> = {
  en: {
    eyebrow: "A separate arena on this server",
    hero: "Equal gear.\nPure skill.",
    intro:
      "Step into the HNMO Arena with standardized characters of your class: ranked 1v1 duels, 5v5 team battles, battle royale, and weekend guild wars.",
    explore: "View Arena rankings",
    worldTitle: "Arena battlegrounds.",
    maps: "Arena maps",
    adventure: "Step into the Arena",
    startTitle: "Join the fight in minutes.",
  },
  vi: {
    eyebrow: "Một đấu trường riêng trên máy chủ này",
    hero: "Cùng trang bị.\nĐọ kỹ năng.",
    intro:
      "Bước vào Đấu trường HNMO với nhân vật chuẩn hóa theo từng class: đấu hạng 1v1, đấu đội 5v5, sinh tồn và bang chiến cuối tuần.",
    explore: "Xem bảng xếp hạng Đấu trường",
    worldTitle: "Chiến trường Đấu trường.",
    maps: "Bản đồ Đấu trường",
    adventure: "Bước vào Đấu trường",
    startTitle: "Vào trận chỉ trong vài phút.",
  },
};

export function resolveWebsiteCopy<K extends string>(
  baseCopy: Record<WebsiteLanguage, Record<K, string>>,
  language: WebsiteLanguage,
  season: WebsiteSeasonKey,
  key: K,
): string {
  if (season === "arena") {
    const arenaText = arenaCopy[language][key];
    if (arenaText !== undefined) return arenaText;
  }
  return baseCopy[language][key];
}

export function shouldHideMasterForSeason(season: WebsiteSeasonKey): boolean {
  return season === "classic" || season === "arena";
}
