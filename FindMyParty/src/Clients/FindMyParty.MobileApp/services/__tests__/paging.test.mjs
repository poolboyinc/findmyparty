import assert from 'node:assert/strict';
import { test } from 'node:test';
import { fetchAllPages } from '../paging.ts';

const serverWith = (total) => {
  const asked = [];
  const fetchPage = async (page) => {
    asked.push(page);
    const start = (page - 1) * 3;
    return Array.from({ length: Math.max(0, Math.min(3, total - start)) }, (_, i) => start + i);
  };
  return { fetchPage, asked };
};

test('a list shorter than a page takes one request', async () => {
  const { fetchPage, asked } = serverWith(2);
  assert.deepEqual(await fetchAllPages(fetchPage, 3), [0, 1]);
  assert.deepEqual(asked, [1]);
});

test('a longer list is read to the end, not cut at the first page', async () => {
  const { fetchPage, asked } = serverWith(7);
  assert.deepEqual(await fetchAllPages(fetchPage, 3), [0, 1, 2, 3, 4, 5, 6]);
  assert.deepEqual(asked, [1, 2, 3]);
});

test('an exact multiple of the page size asks once more and gets an empty page', async () => {
  const { fetchPage, asked } = serverWith(6);
  assert.equal((await fetchAllPages(fetchPage, 3)).length, 6);
  assert.deepEqual(asked, [1, 2, 3]);
});

test('it stops after the page limit', async () => {
  const { fetchPage, asked } = serverWith(1000);
  assert.equal((await fetchAllPages(fetchPage, 3, 2)).length, 6);
  assert.deepEqual(asked, [1, 2]);
});
