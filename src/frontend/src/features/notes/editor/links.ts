/** The addresses a link may have. The server refuses any other. */
export const isAllowedLink = (href: string): boolean =>
  href.length <= 2048 &&
  /^(https?:\/\/|mailto:)[^\s]+$/i.test(href) &&
  // eslint-disable-next-line no-control-regex
  !/[\u0000-\u001f\u007f-\u009f]/.test(href) &&
  URL.canParse(href);
