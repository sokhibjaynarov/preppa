/** The server's limits (`src/Api/Cooks`, `src/Domain`), for the checks a form does before it sends. */
export const limits = {
  price: 10_000_000,
  portions: 1000,
  /** One line of an order. */
  orderPortions: 99,
  orderComment: 500,
  setKinds: 10,
  setPortions: 2,
  fee: 1_000_000,
  perKmFee: 100_000,
  freeSubtotal: 100_000_000,
  siteAbout: 200,
  km: { min: 0.5, max: 100 },
} as const
