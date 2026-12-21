import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';
import { clearAntiforgeryToken } from '../shared/api/antiforgery';
import { setUnauthorizedHandler } from '../shared/api/http';

// jsdom does not implement the modal methods of the dialog element. This stand-in only tracks the
// open state and the close event. Focus trapping and the inert page are browser behaviour that
// jsdom cannot show, so the end-to-end tests in e2e/ cover those.
HTMLDialogElement.prototype.showModal = function showModal() {
  this.setAttribute('open', '');
};
HTMLDialogElement.prototype.close = function close() {
  if (!this.hasAttribute('open')) return;
  this.removeAttribute('open');
  this.dispatchEvent(new Event('close'));
};

afterEach(() => {
  cleanup();
  // Both are held in memory by the API client, and would otherwise carry over from one test to the next.
  clearAntiforgeryToken();
  setUnauthorizedHandler(null);
  // Appearance is saved in browser storage and applied to the root element, which outlive a test.
  window.localStorage.clear();
  document.documentElement.removeAttribute('data-theme');
  document.documentElement.removeAttribute('data-accent');
});
