#!/usr/bin/env bash
# Shows PDF files to programs that owe Druk nothing: qpdf, veraPDF, Poppler. Usage: judge.sh folder
# Files named *-PdfA2b.pdf and *-PdfA2u.pdf are checked as PDF/A; everything has to pass qpdf and be read and drawn by Poppler without a word of complaint.
set -u
folder=${1:?folder with PDF files}
vera=${VERAPDF:-/mnt/ssd/druk/tools/verapdf/verapdf}
bad=0
for file in "$folder"/*.pdf; do
  said=$(qpdf --check "$file" 2>&1) && ! grep -qi warning <<<"$said" || { echo "qpdf: $file"; echo "$said" | tail -5; bad=1; }
  said=$(pdftotext "$file" /dev/null 2>&1; pdffonts "$file" 2>&1 >/dev/null; pdftoppm -r 20 "$file" 2>&1 >/dev/null | head -3)
  [ -z "$said" ] || { echo "poppler: $file: $said"; bad=1; }
done
for flavour in 2b 2u; do
  files=("$folder"/*-PdfA$flavour.pdf)
  [ -e "${files[0]}" ] || continue
  report=$("$vera" --flavour $flavour --format text -v "${files[@]}" 2>&1)
  passed=$(grep -c '^PASS' <<<"$report")
  echo "veraPDF $flavour: $passed of ${#files[@]} pass"
  [ "$passed" = "${#files[@]}" ] || { grep -v '^PASS' <<<"$report" | head -40; bad=1; }
done
[ $bad = 0 ] && echo "all fine"
exit $bad
