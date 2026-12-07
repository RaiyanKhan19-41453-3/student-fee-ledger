/**
 * The brief's discount rule, for live previews: round half-up to whole Taka.
 * Integer arithmetic on hundredths avoids floating-point surprises at .5.
 */
export function discountAmount(totalFee: number, percent: number): number {
  const pctHundredths = Math.round(percent * 100)
  return Math.floor((totalFee * pctHundredths + 5000) / 10000)
}

/**
 * Split a single rounded total discount across courses for DISPLAY ONLY.
 *
 * The stored totals (totalFee, discountAmount, totalPayable) are authoritative;
 * this allocation never goes back to the server. It uses the largest-remainder
 * method so the per-course shares always sum EXACTLY to the total discount
 * (naive per-course half-up rounding does not).
 */
export function allocateDiscount(courseFees: number[], totalDiscount: number): number[] {
  const n = courseFees.length
  if (!n || totalDiscount <= 0) return courseFees.map(() => 0)
  const totalFee = courseFees.reduce((a, b) => a + b, 0)
  if (totalFee <= 0) return courseFees.map(() => 0)

  const exact = courseFees.map(f => (totalDiscount * f) / totalFee)
  const shares = exact.map(x => Math.floor(x))
  let remaining = totalDiscount - shares.reduce((a, b) => a + b, 0)

  // Largest fractional remainder first; ties resolved by course order.
  const order = exact
    .map((x, i) => ({ i, rem: x - Math.floor(x) }))
    .sort((a, b) => b.rem - a.rem || a.i - b.i)

  for (let k = 0; remaining > 0; k = (k + 1) % n, remaining--) shares[order[k].i]++
  return shares
}
