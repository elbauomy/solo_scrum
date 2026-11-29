import Link from "next/link";
import { tabClass } from "@/components/ui";

export function UtilizationTabs({ current }: { current: "day" | "month" }) {
  return (
    <nav className="no-print mb-4 flex flex-wrap gap-1" aria-label="Utilization views">
      <Link href="/utilization" className={tabClass(current === "day")}>Record a day</Link>
      <Link href="/utilization/month" className={tabClass(current === "month")}>Monthly report</Link>
    </nav>
  );
}
