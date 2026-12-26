import { cache } from 'react';
import {
  getActiveListings,
  getSoldListings,
  listingsForBrand,
  priceStats,
  summarizeBrands,
  type CatalogListing,
} from './catalog';
import { listingsForModel, summarizeModels } from './models';
import { hasPriceGuide, priceGuidePath } from './price-guide';

/** One line of the guide index, and of a guide's "more price guides" links. */
export interface GuideEntry {
  brand: string;
  /** Null for a maker's own guide. */
  model: string | null;
  name: string;
  href: string;
  sold: number;
  inStock: number;
  median: number;
  low: number;
  high: number;
}

function entry(
  brand: string,
  model: string | null,
  sold: CatalogListing[],
  inStock: number,
): GuideEntry | null {
  const stats = priceStats(sold);
  if (!stats || !hasPriceGuide(sold.length)) return null;
  return {
    brand,
    model,
    name: model ? `${brand} ${model}` : brand,
    href: priceGuidePath(brand, model),
    sold: sold.length,
    inStock,
    ...stats,
  };
}

/** Every guide there is enough of a record to publish: makers, and their models under them. */
export function listGuides(active: CatalogListing[], sold: CatalogListing[]): GuideEntry[] {
  const guides: GuideEntry[] = [];
  const models = summarizeModels(active, sold);
  for (const summary of [...summarizeBrands(active, sold)].sort((a, b) => b.sold - a.sold)) {
    const brandGuide = entry(
      summary.brand,
      null,
      listingsForBrand(sold, summary.brand),
      summary.inStock,
    );
    if (!brandGuide) continue;
    guides.push(brandGuide);
    for (const model of models
      .filter((m) => m.brand === summary.brand)
      .sort((a, b) => b.sold - a.sold)) {
      const modelGuide = entry(
        model.brand,
        model.model,
        listingsForModel(sold, model.brand, model.model),
        model.inStock,
      );
      if (modelGuide) guides.push(modelGuide);
    }
  }
  return guides;
}

/** Worked out once per render: a page and its title both need it. */
export const loadGuides = cache(async (): Promise<{
  active: CatalogListing[];
  sold: CatalogListing[];
  guides: GuideEntry[];
}> => {
  const [active, sold] = await Promise.all([getActiveListings(), getSoldListings()]);
  return { active, sold, guides: listGuides(active, sold) };
});
