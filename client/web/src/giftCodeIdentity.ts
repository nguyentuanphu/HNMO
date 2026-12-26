/** Bilingual identity-limit messages shared by the game and account page, outside the general dictionaries. */
export function giftCodeIdentityText(result: string | undefined, language: string): string | null {
  const vi = language === 'vi';
  switch (result) {
    case 'AlreadyUsedNetwork': return vi ? 'Gift code này đã được dùng từ mạng này.' : 'This code was already used from this network.';
    case 'AlreadyUsedDevice': return vi ? 'Gift code này đã được dùng trên thiết bị này.' : 'This code was already used on this device.';
    case 'NetworkAddressUnknown': return vi ? 'Chưa xác định được địa chỉ mạng. Hãy kết nối lại rồi thử lại.' : 'Your network address is unavailable. Reconnect and try again.';
    case 'CoinsNotAvailable': return vi ? 'Gift code này chỉ tặng coin, mà hiện chưa thể phát coin. Mã chưa bị tính là đã dùng.' : 'This gift code gives only coins, and coins aren\'t available right now. The code wasn\'t used.';
    default: return null;
  }
}

/** What is added to an accepted code whose coins this server can't give now; empty for every other answer. */
export function giftCodeCoinsNote(coinsLeftOut: boolean | undefined, language: string): string {
  if (!coinsLeftOut) return '';
  return language === 'vi' ? ' Hiện chưa thể phát coin nên phần coin của mã không được trao.' : ' Coins aren\'t available right now, so the code\'s coins weren\'t given.';
}
