import { useEffect, useRef, useState } from "react";
import { Search } from "lucide-react";

interface SearchInputProps {
  /** The committed search term (for example from the URL). */
  value: string;
  /** Called with the trimmed term once typing has paused for `delay` ms. */
  onSearch: (term: string) => void;
  label?: string;
  placeholder?: string;
  delay?: number;
}

/** Debounced search box. Typing updates locally at once; `onSearch` fires after a pause. */
export function SearchInput({ value, onSearch, label = "Search", placeholder, delay = 300 }: SearchInputProps) {
  const [text, setText] = useState(value);
  const onSearchRef = useRef(onSearch);
  onSearchRef.current = onSearch;

  // Follow outside changes (back/forward navigation, cleared filters).
  useEffect(() => setText(value), [value]);

  useEffect(() => {
    if (text.trim() === value) {
      return;
    }
    const timer = setTimeout(() => onSearchRef.current(text.trim()), delay);
    return () => clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only a change of the typed text should (re)start the timer
  }, [text, delay]);

  return (
    <div className="ar-search" role="search">
      <Search className="ar-search__icon" aria-hidden="true" />
      <input
        type="search"
        className="ar-input ar-search__input"
        aria-label={label}
        placeholder={placeholder ?? `${label}…`}
        value={text}
        onChange={(event) => setText(event.target.value)}
      />
    </div>
  );
}
