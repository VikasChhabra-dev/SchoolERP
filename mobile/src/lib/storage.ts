import * as SecureStore from "expo-secure-store";
import { Platform } from "react-native";

/**
 * Tokens and small settings. On phones this is the OS keychain/keystore (expo-secure-store).
 * The web build is a development preview only and keeps values in sessionStorage.
 */
const web = Platform.OS === "web";

export const storage = {
  async get(key: string): Promise<string | null> {
    if (web) {
      try { return sessionStorage.getItem(key); } catch { return null; }
    }
    return SecureStore.getItemAsync(key);
  },
  async set(key: string, value: string): Promise<void> {
    if (web) {
      try { sessionStorage.setItem(key, value); } catch { /* storage unavailable */ }
      return;
    }
    await SecureStore.setItemAsync(key, value, { keychainAccessible: SecureStore.AFTER_FIRST_UNLOCK });
  },
  async remove(key: string): Promise<void> {
    if (web) {
      try { sessionStorage.removeItem(key); } catch { /* ignore */ }
      return;
    }
    await SecureStore.deleteItemAsync(key);
  },
};

export const KEYS = {
  session: "erp.session",
  schoolCode: "erp.schoolCode",
  language: "erp.language",
  theme: "erp.theme",
  activeRole: "erp.activeRole",
  childId: "erp.childId",
  pushToken: "erp.pushToken",
} as const;
