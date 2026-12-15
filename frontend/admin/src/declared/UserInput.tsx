import { useEffect, useState, type KeyboardEvent } from "react";
import { api } from "../api/client";
import { Button } from "../ui/Button";

/** A user as `GET users/lookup` returns it. */
interface LookupUser {
  id: string;
  displayName: string | null;
  email: string | null;
}

const TAKE = 10;
const DELAY = 250;

const nameOf = (user: LookupUser) => user.displayName || user.email || user.id;

const request = (query: Record<string, string>) => api<LookupUser[]>(`/users/lookup?${new URLSearchParams(query).toString()}`);

/** The search returns enabled users only; `permission` narrows the matches to users who hold it. */
const search = (text: string, permission: string | null) => request({ search: text, take: String(TAKE), ...(permission ? { permission } : {}) });

/** The stored user: none or one, a disabled user included. */
const byId = (id: string) => request({ id });

interface UserInputProps {
  id: string;
  name: string;
  disabled: boolean;
  required: boolean;
  "aria-invalid": true | undefined;
  "aria-describedby": string | undefined;
  permission: string | null;
  /** The selected user's id, or "". */
  value: string;
  onChange: (id: string) => void;
}

/** A user picker (ARIA combobox): type, choose a match; the name and email of the chosen user are shown. */
export function UserInput({ id, name, disabled, required, permission, value, onChange, "aria-invalid": invalid, "aria-describedby": describedBy }: UserInputProps) {
  /** What is being typed; null while the box shows the selected user. */
  const [query, setQuery] = useState<string | null>(null);
  const [open, setOpen] = useState(false);
  const [matches, setMatches] = useState<LookupUser[] | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  const [active, setActive] = useState(0);
  const [known, setKnown] = useState<LookupUser | null>(null);
  const [missing, setMissing] = useState<string | null>(null);

  const selected = value && known?.id === value ? known : null;

  // The user already stored in the record, whatever their state or permissions are now.
  useEffect(() => {
    if (!value || known?.id === value) return;
    let cancelled = false;
    byId(value)
      .then((users) => {
        if (cancelled) return;
        const found = users.find((user) => user.id.toLowerCase() === value.toLowerCase());
        if (found) setKnown({ ...found, id: value });
        else setMissing(value);
      })
      .catch(() => !cancelled && setMissing(value));
    return () => {
      cancelled = true;
    };
  }, [value, known]);

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setMatches(null);
    setFailure(null);
    const timer = setTimeout(() => {
      search(query?.trim() ?? "", permission)
        .then((users) => {
          if (cancelled) return;
          setMatches(users);
          setActive(0);
        })
        .catch((error: unknown) => !cancelled && setFailure(error instanceof Error ? error.message : "Unknown error"));
    }, DELAY);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [open, query, permission]);

  const listId = `${id}-list`;
  const optionId = (index: number) => `${id}-option-${index}`;
  const shown = open ? (matches ?? []) : [];
  const unknown = value !== "" && !selected && missing === value;

  function close() {
    setOpen(false);
    setQuery(null);
  }

  function pick(user: LookupUser) {
    setKnown(user);
    onChange(user.id);
    close();
  }

  function leave() {
    // Erasing the text of an optional field clears it; anything else typed but not picked is dropped.
    if (query === "" && !required) onChange("");
    close();
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      if (!open) {
        setOpen(true);
      } else if (shown.length > 0) {
        setActive((index) => (index + (event.key === "ArrowDown" ? 1 : shown.length - 1)) % shown.length);
      }
    } else if (event.key === "Enter" && open) {
      event.preventDefault();
      const user = shown[active];
      if (user) pick(user);
    } else if (event.key === "Escape" && (open || query !== null)) {
      event.preventDefault();
      close();
    }
  }

  let status = "";
  if (open) {
    if (failure) status = `Could not search users: ${failure}`;
    else if (matches === null) status = "Searching…";
    else if (matches.length === 0) status = "No users found.";
  }

  return (
    <>
      <div className="ar-userpicker">
        <div className="ar-userpicker__box">
          <input
            id={id}
            name={name}
            type="text"
            role="combobox"
            className="ar-input ar-userpicker__input"
            autoComplete="off"
            placeholder="Search by name or email…"
            disabled={disabled}
            required={required}
            aria-invalid={invalid}
            aria-describedby={[describedBy, `${id}-user`].filter(Boolean).join(" ")}
            aria-autocomplete="list"
            aria-expanded={open}
            aria-controls={listId}
            aria-activedescendant={shown[active] ? optionId(active) : undefined}
            value={query ?? (selected ? nameOf(selected) : unknown ? value : "")}
            onChange={(event) => {
              setQuery(event.target.value);
              setOpen(true);
            }}
            onClick={() => setOpen(true)}
            onKeyDown={onKeyDown}
            onBlur={leave}
          />
          <ul id={listId} role="listbox" aria-label="Matching users" className="ar-userpicker__list" hidden={shown.length === 0}>
            {shown.map((user, index) => (
              <li
                key={user.id}
                id={optionId(index)}
                role="option"
                aria-selected={index === active}
                className="ar-userpicker__option"
                // Keeps the focus in the box, so the blur does not close the list before the click.
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => pick(user)}
              >
                <span>{nameOf(user)}</span>
                {user.email && <span className="ar-muted">{user.email}</span>}
              </li>
            ))}
          </ul>
        </div>
        {!required && value !== "" && (
          <Button
            variant="ghost"
            disabled={disabled}
            onClick={() => {
              onChange("");
              close();
            }}
          >
            Clear
          </Button>
        )}
      </div>
      <p id={`${id}-user`} className="ar-field__helper">
        {selected ? selected.email : unknown ? "No name found for this user." : ""}
      </p>
      <p role="status" className="ar-field__helper">
        {status}
      </p>
    </>
  );
}
