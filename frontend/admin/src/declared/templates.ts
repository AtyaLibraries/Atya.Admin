import type { DeclaredPage } from "../manifest/pages";

/** Values a `{name}` placeholder can come from, in order of priority (route parameters first). */
export type Sources = readonly (object | null | undefined)[];

export type RouteParams = Record<string, string>;

export interface PageMatch {
  page: DeclaredPage;
  params: RouteParams;
}

const PLACEHOLDER = /\{([^{}/]+)\}/g;

const segmentsOf = (path: string) => path.split("/").filter(Boolean);

const isParameter = (segment: string) => segment.startsWith("{") && segment.endsWith("}");

function decode(segment: string): string {
  try {
    return decodeURIComponent(segment);
  } catch {
    return segment;
  }
}

/** The route parameters when `pathname` matches `route` (`{x}` is one segment), otherwise null. */
export function matchRoute(route: string, pathname: string): RouteParams | null {
  const pattern = segmentsOf(route);
  const actual = segmentsOf(pathname);
  if (pattern.length !== actual.length) {
    return null;
  }

  const params: RouteParams = {};
  for (const [index, segment] of pattern.entries()) {
    const value = actual[index] ?? "";
    if (isParameter(segment)) {
      params[segment.slice(1, -1)] = decode(value);
    } else if (segment !== value) {
      return null;
    }
  }
  return params;
}

/** "1" for a literal segment, "0" for a parameter: the greater string is the more specific route. */
const specificity = (route: string) => segmentsOf(route).map((segment) => (isParameter(segment) ? "0" : "1")).join("");

/** The declared page for a location. `/products/new` wins over `/products/{id}`. */
export function findPage(pages: readonly DeclaredPage[], pathname: string): PageMatch | null {
  let best: PageMatch | null = null;
  for (const page of pages) {
    const params = matchRoute(page.route, pathname);
    if (params && (!best || specificity(page.route) > specificity(best.page.route))) {
      best = { page, params };
    }
  }
  return best;
}

/** The closest declared page above `pathname`, for "Back" links. */
export function findParentPage(pages: readonly DeclaredPage[], pathname: string): (PageMatch & { path: string }) | null {
  const segments = segmentsOf(pathname);
  for (let length = segments.length - 1; length > 0; length--) {
    const path = "/" + segments.slice(0, length).join("/");
    const match = findPage(pages, path);
    if (match) {
      return { ...match, path };
    }
  }
  return null;
}

function lookup(name: string, sources: Sources): string | null {
  for (const source of sources) {
    if (source && Object.hasOwn(source, name)) {
      const value = (source as Record<string, unknown>)[name];
      if ((typeof value === "string" && value !== "") || typeof value === "number" || typeof value === "boolean") {
        return String(value);
      }
    }
  }
  return null;
}

function fill(template: string, sources: Sources, encode: (value: string) => string | null): string | null {
  let unresolved = false;
  const result = template.replace(PLACEHOLDER, (_, name: string) => {
    const value = lookup(name, sources);
    const encoded = value === null ? null : encode(value);
    unresolved ||= encoded === null;
    return encoded ?? "";
  });
  return unresolved ? null : result;
}

/**
 * Fills a route or endpoint template, URL-encoding each value. Null when a placeholder has no value:
 * the caller shows an error instead of following a broken path. "." and ".." would change the path, so they do not count.
 */
export function fillPath(template: string, ...sources: Sources): string | null {
  return fill(template, sources, (value) => (value === "." || value === ".." ? null : encodeURIComponent(value)));
}

/** Fills a title: plain text, not encoded. */
export function fillText(template: string, ...sources: Sources): string | null {
  return fill(template, sources, (value) => value);
}
