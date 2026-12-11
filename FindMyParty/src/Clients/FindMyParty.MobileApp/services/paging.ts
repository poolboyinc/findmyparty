// Reading a list the server hands out in pages. Pure, tested in services/__tests__/paging.test.mjs.

/**
 * Asks for page 1, 2, ... of `pageSize` until a page comes back short, so a long list is not cut off at
 * the first page. Stops after `maxPages` as a guard against a server that never says it is done.
 */
export async function fetchAllPages<T>(
  fetchPage: (page: number) => Promise<T[]>,
  pageSize: number,
  maxPages = 10,
): Promise<T[]> {
  const all: T[] = [];
  for (let page = 1; page <= maxPages; page++) {
    const items = await fetchPage(page);
    all.push(...items);
    if (items.length < pageSize) break;
  }
  return all;
}

/** Drops repeats by id, keeping the first. Pages can overlap when items share a sort key. */
export function uniqueById<T extends { id: string }>(items: T[]): T[] {
  const seen = new Set<string>();
  return items.filter((item) => (seen.has(item.id) ? false : (seen.add(item.id), true)));
}
