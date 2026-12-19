/** Shared non-dismissible Beta badge and player notice for payment-related website pages (i309). */

export const PAYMENTS_BETA_TEXT: Readonly<Record<'en' | 'vi', string>> = {
  en: "Payments are in beta. This server's host runs and is responsible for them; contact the host about any payment.",
  vi: 'Tính năng thanh toán đang ở giai đoạn beta. Chủ máy chủ này vận hành và chịu trách nhiệm về thanh toán; hãy liên hệ chủ máy chủ khi có vấn đề về thanh toán.',
};

export function createPaymentsBetaBadge(lang: 'en' | 'vi'): HTMLSpanElement {
  const badge = document.createElement('span');
  badge.className = 'hn-beta-badge';
  badge.dataset.betaBadge = 'payments';
  badge.title = lang === 'vi'
    ? 'Tính năng thanh toán đang ở giai đoạn beta.'
    : 'Payments are in beta.';
  badge.textContent = 'Beta';
  return badge;
}

export function createPaymentsBetaNotice(lang: 'en' | 'vi', id?: string): HTMLDivElement {
  const notice = document.createElement('div');
  notice.className = 'hn-payments-beta-notice';
  if (id) {
    notice.id = id;
  }
  notice.setAttribute('role', 'note');
  notice.dataset.betaNotice = 'payments';
  const text = document.createElement('span');
  text.textContent = PAYMENTS_BETA_TEXT[lang];
  notice.append(createPaymentsBetaBadge(lang), ' ', text);
  return notice;
}
