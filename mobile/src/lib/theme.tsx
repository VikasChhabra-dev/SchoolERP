import { useColorScheme as useNativewindScheme } from "nativewind";
import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { KEYS, storage } from "./storage";

export type ThemePref = "system" | "light" | "dark";

/** Raw colours for places that can't take classNames (tab bar, icons, status bar). */
export const palette = {
  light: { bg: "#F8FAFC", card: "#FFFFFF", text: "#0F172A", muted: "#64748B", border: "#E2E8F0", primary: "#2563EB", secondary: "#0D9488" },
  dark: { bg: "#020617", card: "#0F172A", text: "#F1F5F9", muted: "#94A3B8", border: "#1E293B", primary: "#60A5FA", secondary: "#2DD4BF" },
};

const Ctx = createContext<{ pref: ThemePref; setPref: (p: ThemePref) => void; dark: boolean; colors: typeof palette.light }>({
  pref: "system", setPref: () => {}, dark: false, colors: palette.light,
});

export function ThemeProvider({ children }: { children: ReactNode }) {
  const { colorScheme, setColorScheme } = useNativewindScheme();
  const [pref, setPrefState] = useState<ThemePref>("system");
  useEffect(() => {
    storage.get(KEYS.theme).then((v) => {
      if (v === "light" || v === "dark" || v === "system") { setPrefState(v); setColorScheme(v); }
    });
  }, [setColorScheme]);
  const setPref = (p: ThemePref) => { setPrefState(p); setColorScheme(p); void storage.set(KEYS.theme, p); };
  const dark = colorScheme === "dark";
  return <Ctx.Provider value={{ pref, setPref, dark, colors: dark ? palette.dark : palette.light }}>{children}</Ctx.Provider>;
}

export const useTheme = () => useContext(Ctx);
