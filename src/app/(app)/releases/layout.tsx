import { notFound } from "next/navigation";
import type { ReactNode } from "react";
import { RELEASES_ENABLED } from "@/lib/features";

/** Releases are switched off for now (see src/lib/features.ts): every Releases page answers "not found". */
export default function ReleasesLayout({ children }: { children: ReactNode }) {
  if (!RELEASES_ENABLED) notFound();
  return children;
}
