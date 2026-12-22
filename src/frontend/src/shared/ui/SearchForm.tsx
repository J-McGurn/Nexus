import { useRef, useState, type FormEvent } from 'react';
import { Button } from './Button';
import { TextField } from './TextField';
import './SearchForm.css';

export const searchMaxLength = 100;

interface SearchFormProps {
  /** The visible label of the field, which also names the search landmark. */
  label: string;
  /** The search that is in effect, from the address. */
  value: string;
  onSearch: (value: string) => void;
}

/** A search that runs when it is submitted, not on every key press. */
export function SearchForm({ label, value, onSearch }: SearchFormProps) {
  const [draft, setDraft] = useState(value);
  const [applied, setApplied] = useState(value);
  const [error, setError] = useState<string>();
  const input = useRef<HTMLInputElement>(null);

  // The address can change without the form, for example with the browser's back button.
  if (applied !== value) {
    setApplied(value);
    setDraft(value);
    setError(undefined);
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const search = draft.trim();
    if (search.length > searchMaxLength) {
      setError(
        `The search text must be at most ${searchMaxLength} characters.`,
      );
      input.current?.focus();
      return;
    }
    setError(undefined);
    onSearch(search);
  }

  return (
    <form
      role="search"
      aria-label={label}
      className="search-form"
      onSubmit={submit}
    >
      <TextField
        ref={input}
        type="search"
        label={label}
        value={draft}
        error={error}
        onChange={(event) => setDraft(event.target.value)}
      />
      <div className="search-actions">
        <Button type="submit" variant="quiet">
          Search
        </Button>
        {value !== '' && (
          <Button
            variant="quiet"
            onClick={() => {
              setDraft('');
              setError(undefined);
              // This button is about to disappear, so focus goes back to the field.
              input.current?.focus();
              onSearch('');
            }}
          >
            Clear search
          </Button>
        )}
      </div>
    </form>
  );
}
