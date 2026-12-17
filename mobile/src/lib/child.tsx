import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { useChildren } from "./queries";
import { KEYS, storage } from "./storage";
import type { ChildSummary } from "./types";

/** The parent's selected child, shared by every parent tab and remembered between launches. */
const Ctx = createContext<{ children: ChildSummary[]; child: ChildSummary | null; select: (id: string) => void; loading: boolean; error: unknown; refetch: () => void }>({
  children: [], child: null, select: () => {}, loading: true, error: null, refetch: () => {},
});

export function ChildProvider({ children: node }: { children: ReactNode }) {
  const q = useChildren();
  const [picked, setPicked] = useState<string | null>(null);
  useEffect(() => { storage.get(KEYS.childId).then(setPicked); }, []);
  const list = q.data ?? [];
  const child = list.find((c) => c.studentId === picked) ?? list.find((c) => c.status === "Active") ?? list[0] ?? null;
  const select = (id: string) => { setPicked(id); void storage.set(KEYS.childId, id); };
  return <Ctx.Provider value={{ children: list, child, select, loading: q.isLoading, error: q.error, refetch: () => void q.refetch() }}>{node}</Ctx.Provider>;
}

export const useChild = () => useContext(Ctx);
