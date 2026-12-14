'use strict';

function parseRows(csvText) {
  const rows = [];
  let skipped = 0;
  for (const rawLine of csvText.split('\n')) {
    const line = rawLine.trim();
    if (line === '' || line.startsWith('#')) continue;
    const parts = line.split(',');
    const category = parts.length === 3 ? parts[1].trim().toLowerCase() : '';
    const amount = parts.length === 3 ? Number(parts[2]) : NaN;
    if (parts.length !== 3 || category === '' || parts[2].trim() === '' || Number.isNaN(amount)) {
      skipped += 1;
      continue;
    }
    rows.push({ name: parts[0].trim(), category, amount });
  }
  return { rows, skipped };
}

function summarize(rows) {
  const byCategory = new Map();
  let total = 0;
  for (const row of rows) {
    const entry = byCategory.get(row.category) || { category: row.category, total: 0, count: 0 };
    entry.total += row.amount;
    entry.count += 1;
    byCategory.set(row.category, entry);
    total += row.amount;
  }
  const categories = [...byCategory.values()].sort(
    (a, b) => b.total - a.total || (a.category < b.category ? -1 : a.category > b.category ? 1 : 0),
  );
  return { categories, total };
}

function formatReport(summary, skipped = 0) {
  let out = '';
  for (const entry of summary.categories) {
    out += `${entry.category}: ${entry.total.toFixed(2)} (${entry.count})\n`;
  }
  out += `TOTAL: ${summary.total.toFixed(2)}\n`;
  if (skipped > 0) {
    out += `skipped lines: ${skipped}\n`;
  }
  return out;
}

function buildReport(csvText) {
  const { rows, skipped } = parseRows(csvText);
  return formatReport(summarize(rows), skipped);
}

module.exports = { buildReport, parseRows, summarize, formatReport };
