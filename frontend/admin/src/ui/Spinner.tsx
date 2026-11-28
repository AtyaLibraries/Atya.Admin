/** Arcline spinner with an accessible label. */
export function Spinner({ label }: { label: string }) {
  return (
    <div className="ar-spinner-block" role="status">
      <span className="ar-spinner" aria-hidden="true" />
      <span className="ar-muted">{label}</span>
    </div>
  );
}
