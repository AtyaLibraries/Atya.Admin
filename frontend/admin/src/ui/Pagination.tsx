import { ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "./Button";

interface PaginationProps {
  page: number;
  totalPages: number;
  totalCount: number;
  onPageChange: (page: number) => void;
  /** Noun for the total, e.g. "users". */
  noun?: string;
}

/** "Page x of y", previous / next and the total count. */
export function Pagination({ page, totalPages, totalCount, onPageChange, noun = "items" }: PaginationProps) {
  const pages = Math.max(totalPages, 1);
  return (
    <nav className="ar-pagination" aria-label="Pagination">
      <p className="ar-muted">
        <span aria-live="polite">
          Page {page} of {pages}
        </span>{" "}
        · {totalCount} {noun}
      </p>
      <div className="ar-pagination__buttons">
        <Button icon={<ChevronLeft aria-hidden="true" />} disabled={page <= 1} onClick={() => onPageChange(page - 1)}>
          Previous
        </Button>
        <Button icon={<ChevronRight aria-hidden="true" />} disabled={page >= pages} onClick={() => onPageChange(page + 1)}>
          Next
        </Button>
      </div>
    </nav>
  );
}
