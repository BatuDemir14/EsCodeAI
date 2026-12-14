'use strict';

// Turns "name,category,amount" lines into a text report. It works, but everything lives in one function.
function buildReport(csvText) {
  var lines = csvText.split('\n');
  var totals = {};
  var counts = {};
  var grand = 0;
  var skipped = 0;
  for (var i = 0; i < lines.length; i++) {
    var line = lines[i].trim();
    if (line === '' || line.charAt(0) === '#') {
      continue;
    }
    var parts = line.split(',');
    if (parts.length !== 3) {
      skipped = skipped + 1;
      continue;
    }
    var category = parts[1].trim().toLowerCase();
    var amount = Number(parts[2]);
    if (category === '' || parts[2].trim() === '' || isNaN(amount)) {
      skipped = skipped + 1;
      continue;
    }
    if (totals[category] === undefined) {
      totals[category] = 0;
      counts[category] = 0;
    }
    totals[category] = totals[category] + amount;
    counts[category] = counts[category] + 1;
    grand = grand + amount;
  }
  var names = Object.keys(totals);
  names.sort(function (a, b) {
    if (totals[b] !== totals[a]) {
      return totals[b] - totals[a];
    }
    return a < b ? -1 : a > b ? 1 : 0;
  });
  var out = '';
  for (var j = 0; j < names.length; j++) {
    out = out + names[j] + ': ' + totals[names[j]].toFixed(2) + ' (' + counts[names[j]] + ')\n';
  }
  out = out + 'TOTAL: ' + grand.toFixed(2) + '\n';
  if (skipped > 0) {
    out = out + 'skipped lines: ' + skipped + '\n';
  }
  return out;
}

module.exports = { buildReport };
