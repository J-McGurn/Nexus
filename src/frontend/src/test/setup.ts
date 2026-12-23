import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterEach } from 'vitest';
import { resetStores } from '../features/notes/sessionStore';
import { clearAntiforgeryToken } from '../shared/api/antiforgery';
import { setUnauthorizedHandler } from '../shared/api/http';

// How long findBy and waitFor wait. The default of a second is too short on a busy machine.
configure({ asyncUtilTimeout: 5_000 });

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

// The editor measures text to place the caret and scroll to it. jsdom lays nothing out, so there is nothing to measure.
const noRects = () => Object.assign([], { item: () => null }) as DOMRectList;
const emptyRect = () => new DOMRect(0, 0, 0, 0);
Range.prototype.getClientRects = noRects;
Range.prototype.getBoundingClientRect = emptyRect;
document.elementFromPoint = () => null;

afterEach(() => {
  cleanup();
  // Open notes are held outside the components, and would otherwise carry over too.
  resetStores();
  // Both are held in memory by the API client, and would otherwise carry over from one test to the next.
  clearAntiforgeryToken();
  setUnauthorizedHandler(null);
  // Appearance is saved in browser storage and applied to the root element, which outlive a test.
  window.localStorage.clear();
  document.documentElement.removeAttribute('data-theme');
  document.documentElement.removeAttribute('data-accent');
});
