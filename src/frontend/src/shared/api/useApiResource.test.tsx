import { act, renderHook, waitFor } from '@testing-library/react';
import { StrictMode } from 'react';
import { describe, expect, it } from 'vitest';
import { ApiError } from './http';
import { useApiResource } from './useApiResource';

/** A load whose answers the test gives, in any order. */
function controlled() {
  const calls: {
    signal: AbortSignal;
    resolve: (value: string) => void;
    reject: (error: unknown) => void;
  }[] = [];
  const load = (signal: AbortSignal) =>
    new Promise<string>((resolve, reject) => {
      calls.push({ signal, resolve, reject });
    });
  return { calls, load };
}

describe('useApiResource', () => {
  it('reports loading, then the value', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load));
    expect(result.current.state).toEqual({ kind: 'loading' });

    await act(async () => calls[0]!.resolve('first'));

    expect(result.current.state).toEqual({ kind: 'success', value: 'first' });
    expect(result.current.lastValue).toBe('first');
  });

  it('reports the message and status of a failure, and loads again on reload', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load));

    await act(async () => calls[0]!.reject(new ApiError('Gone.', 404)));
    expect(result.current.state).toEqual({
      kind: 'error',
      message: 'Gone.',
      status: 404,
    });

    act(() => result.current.reload());
    expect(result.current.state).toEqual({ kind: 'loading' });
    await act(async () => calls[1]!.resolve('again'));
    expect(result.current.state).toEqual({ kind: 'success', value: 'again' });
  });

  it('keeps the content on screen while it refreshes', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load));
    await act(async () => calls[0]!.resolve('old'));

    act(() => result.current.refresh());

    expect(result.current.state).toEqual({ kind: 'success', value: 'old' });
    await act(async () => calls[1]!.resolve('new'));
    expect(result.current.state).toEqual({ kind: 'success', value: 'new' });
  });

  it('keeps the content when a refresh fails, and says so until one succeeds', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load));
    await act(async () => calls[0]!.resolve('old'));

    act(() => result.current.refresh());
    await act(async () => calls[1]!.reject(new ApiError('Unreachable.', null)));

    expect(result.current.state).toEqual({ kind: 'success', value: 'old' });
    expect(result.current.refreshError).toBe('Unreachable.');

    act(() => result.current.refresh());
    await act(async () => calls[2]!.resolve('new'));
    expect(result.current.state).toEqual({ kind: 'success', value: 'new' });
    expect(result.current.refreshError).toBeNull();
  });

  it('gives up the content when a refresh finds that the record is gone', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load));
    await act(async () => calls[0]!.resolve('old'));

    act(() => result.current.refresh());
    await act(async () => calls[1]!.reject(new ApiError('Gone.', 404)));

    expect(result.current.state).toMatchObject({ kind: 'error', status: 404 });
  });

  it('loads for a new key, abandons the previous request and ignores its late answer', async () => {
    const { calls, load } = controlled();
    const { result, rerender } = renderHook(
      ({ name }) => useApiResource(name, load),
      { initialProps: { name: 'a' } },
    );

    rerender({ name: 'b' });
    expect(calls[0]!.signal.aborted).toBe(true);
    expect(result.current.state).toEqual({ kind: 'loading' });

    await act(async () => calls[1]!.resolve('for b'));
    await act(async () => calls[0]!.resolve('late for a'));

    expect(result.current.state).toEqual({ kind: 'success', value: 'for b' });
  });

  it('does not load again only because the load function is a new one', async () => {
    const { calls, load } = controlled();
    const { rerender } = renderHook(() =>
      useApiResource('a', (signal) => load(signal)),
    );
    await act(async () => calls[0]!.resolve('x'));

    rerender();
    rerender();

    expect(calls).toHaveLength(1);
  });

  it('abandons the request when it is unmounted', () => {
    const { calls, load } = controlled();
    const { unmount } = renderHook(() => useApiResource('a', load));

    unmount();

    expect(calls[0]!.signal.aborted).toBe(true);
  });

  it('works when effects run twice, as they do in StrictMode', async () => {
    const { calls, load } = controlled();
    const { result } = renderHook(() => useApiResource('a', load), {
      wrapper: StrictMode,
    });

    await act(async () => calls.at(-1)!.resolve('value'));

    await waitFor(() =>
      expect(result.current.state).toEqual({ kind: 'success', value: 'value' }),
    );
    expect(calls.slice(0, -1).every((call) => call.signal.aborted)).toBe(true);
  });
});
