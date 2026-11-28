import sys
orig, new, orig_after, new_after = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
a = open(orig, encoding="utf-8").read()
b = open(new, encoding="utf-8").read()
ia, ib = a.split("\n"), b.split("\n")
# Compare everything before the changed region and after it.
print("identical head (0..orig_after):", ia[:orig_after] == ib[:orig_after])
print("identical tail (orig_after..end):", ia[orig_after:] == ib[new_after:])
# also: lines 1..37 (before levels content) identical?
print("identical pre-levels (lines 1..37):", ia[:37] == ib[:37])
