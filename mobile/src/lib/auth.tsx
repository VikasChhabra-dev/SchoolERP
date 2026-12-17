import { useQueryClient } from "@tanstack/react-query";
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { Platform } from "react-native";
import { api, clearSession, currentSession, loadSession, publicPost, saveSession, setSessionEndedHandler } from "./api";
import { unregisterPush } from "./push";
import { KEYS, storage } from "./storage";
import type { AuthResponse, Role, TwoFactorChallenge, UserProfile } from "./types";

const APP_ROLES: Role[] = ["Student", "Parent", "Teacher"];

/** Which roles this build may open (APP_VARIANT): the Parent app only shows the parent experience, etc. */
const variant = process.env.EXPO_PUBLIC_APP_VARIANT ?? "all";
const allowed = (r: Role) => variant === "all" || variant === r.toLowerCase();

/** Shown in "Where you're signed in" on the website, e.g. "Android · Parent app". */
const DEVICE = `${Platform.OS === "ios" ? "iPhone / iPad" : Platform.OS === "android" ? "Android" : "Phone"} · ${variant === "all" ? "School app" : `${variant[0].toUpperCase()}${variant.slice(1)} app`}`;

/** "done": signed in. "twoFactor": ask for the authenticator code, then call verifyTwoFactor. */
export type SignInStep = "done" | "twoFactor";

type AuthState = {
  ready: boolean;
  user: UserProfile | null;
  roles: Role[];
  activeRole: Role | null;
  setActiveRole: (r: Role) => void;
  signIn: (schoolCode: string, identifier: string, password: string) => Promise<SignInStep>;
  signInWithOtp: (schoolCode: string, identifier: string, code: string) => Promise<SignInStep>;
  verifyTwoFactor: (code: string) => Promise<void>;
  signOut: () => Promise<void>;
  refreshUser: () => Promise<void>;
};

const Ctx = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient();
  const [ready, setReady] = useState(false);
  const [user, setUser] = useState<UserProfile | null>(null);
  const [activeRole, setActive] = useState<Role | null>(null);
  const pending = useRef<{ schoolCode: string; challenge: string } | null>(null);

  const roles = useMemo(() => (user?.roles ?? []).filter((r): r is Role => APP_ROLES.includes(r as Role) && allowed(r as Role)), [user]);

  const adopt = useCallback(async (u: UserProfile) => {
    setUser(u);
    const usable = u.roles.filter((r): r is Role => APP_ROLES.includes(r as Role) && allowed(r as Role));
    const saved = (await storage.get(KEYS.activeRole)) as Role | null;
    setActive(saved && usable.includes(saved) ? saved : usable[0] ?? null);
  }, []);

  const endLocally = useCallback(async () => {
    await clearSession();
    qc.clear();
    setUser(null);
    setActive(null);
  }, [qc]);

  useEffect(() => {
    setSessionEndedHandler(() => { void endLocally(); });
    (async () => {
      if (await loadSession()) {
        try { await adopt(await api.get<UserProfile>("/auth/me")); } catch { await endLocally(); }
      }
      setReady(true);
    })();
  }, [adopt, endLocally]);

  const complete = async (schoolCode: string, r: AuthResponse) => {
    await saveSession(r);
    await storage.set(KEYS.schoolCode, schoolCode.toUpperCase());
    await adopt(r.user);
  };

  const step = async (schoolCode: string, r: AuthResponse | TwoFactorChallenge): Promise<SignInStep> => {
    if ("requiresTwoFactor" in r && r.requiresTwoFactor) {
      pending.current = { schoolCode, challenge: r.challengeToken };
      return "twoFactor";
    }
    pending.current = null;
    await complete(schoolCode, r as AuthResponse);
    return "done";
  };

  const value: AuthState = {
    ready, user, roles, activeRole,
    setActiveRole: (r) => { setActive(r); void storage.set(KEYS.activeRole, r); qc.clear(); },
    signIn: async (schoolCode, identifier, password) =>
      step(schoolCode, await publicPost<AuthResponse | TwoFactorChallenge>("/auth/login", { schoolCode, identifier, password, deviceInfo: DEVICE })),
    signInWithOtp: async (schoolCode, identifier, code) =>
      step(schoolCode, await publicPost<AuthResponse | TwoFactorChallenge>("/auth/otp/login", { schoolCode, identifier, code, deviceInfo: DEVICE })),
    verifyTwoFactor: async (code) => {
      const p = pending.current;
      if (!p) throw new Error("This sign-in has expired. Please start again.");
      await complete(p.schoolCode, await publicPost<AuthResponse>("/auth/2fa", { challengeToken: p.challenge, code, deviceInfo: DEVICE }));
      pending.current = null;
    },
    signOut: async () => {
      const s = currentSession();
      try {
        await unregisterPush();
        if (s) await api.post("/auth/logout", { refreshToken: s.refreshToken });
      } catch { /* sign out locally regardless */ }
      await endLocally();
    },
    refreshUser: async () => { await adopt(await api.get<UserProfile>("/auth/me")); },
  };
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useAuth() {
  const c = useContext(Ctx);
  if (!c) throw new Error("useAuth outside AuthProvider");
  return c;
}
