import Constants from "expo-constants";
import * as Device from "expo-device";
import * as Notifications from "expo-notifications";
import { AndroidImportance } from "expo-notifications";
import { router } from "expo-router";
import { useEffect } from "react";
import { Platform } from "react-native";
import { api } from "./api";
import { KEYS, storage } from "./storage";

/**
 * Registers this phone with the API using an Expo push token. The server sends through Expo's push service,
 * which delivers with Firebase (Android) and APNs (iPhone) — no server keys live in the app.
 * Needs the EAS project id (app.config extra.eas.projectId, or EXPO_PUBLIC_EAS_PROJECT_ID).
 * Returns whether notifications are enabled.
 */
export async function registerForPush(): Promise<boolean> {
  if (Platform.OS === "web" || !Device.isDevice) return false;
  try {
    if (Platform.OS === "android") {
      await Notifications.setNotificationChannelAsync("default", { name: "School updates", importance: AndroidImportance.HIGH });
    }
    let { status } = await Notifications.getPermissionsAsync();
    if (status !== "granted") status = (await Notifications.requestPermissionsAsync()).status;
    if (status !== "granted") return false;

    const projectId = (Constants.expoConfig?.extra as { eas?: { projectId?: string } } | undefined)?.eas?.projectId ?? process.env.EXPO_PUBLIC_EAS_PROJECT_ID;
    if (!projectId) return false;
    const { data: token } = await Notifications.getExpoPushTokenAsync({ projectId });
    const old = await storage.get(KEYS.pushToken);
    if (old && old !== token) await api.del(`/me/devices?token=${encodeURIComponent(old)}`).catch(() => undefined);
    await api.post("/me/devices", { token, platform: Platform.OS });
    await storage.set(KEYS.pushToken, token);
    return true;
  } catch {
    // No Play services, simulator, offline, etc. The app works without push; the inbox still shows everything.
    return false;
  }
}

export async function unregisterPush() {
  const token = await storage.get(KEYS.pushToken);
  if (!token) return;
  try { await api.del(`/me/devices?token=${encodeURIComponent(token)}`); } finally { await storage.remove(KEYS.pushToken); }
}

/** Where a notification leads in the app (the same types as the inbox). */
export function routeFor(type: string, dataJson?: string | null): string {
  let data: Record<string, string> = {};
  try { data = dataJson ? JSON.parse(dataJson) : {}; } catch { /* plain */ }
  if (type.startsWith("ANNOUNCEMENT") && data.announcementId) return `/notices/${data.announcementId}`;
  if (type === "MESSAGE_NEW" && data.threadId) return `/messages/${data.threadId}`;
  if (type.startsWith("MEETING_")) return "/meetings";
  if (type.startsWith("SUBSTITUTION_")) return "/timetable";
  if (type.startsWith("LIBRARY_")) return data.studentId ? `/library?studentId=${data.studentId}` : "/library";
  if (type === "BUS_APPROACHING" || type === "TRANSPORT_ASSIGNED") return data.studentId ? `/transport?studentId=${data.studentId}` : "/transport";
  if (type === "PAYMENT_RECEIVED" || type.startsWith("FEE") || type.startsWith("REFUND")) return "/fees";
  return "/inbox";
}

/** Opens the right screen when a notification is tapped (also the one that launched the app) and marks it read. */
export function useNotificationTaps() {
  useEffect(() => {
    if (Platform.OS === "web") return;
    const open = (r: Notifications.NotificationResponse | null) => {
      const d = r?.notification.request.content.data as { type?: string; notificationId?: string; data?: string } | undefined;
      if (!d?.type) return;
      if (d.notificationId) void api.post(`/inbox/${d.notificationId}/read`).catch(() => undefined);
      router.push(routeFor(d.type, d.data) as never);
    };
    const last = Notifications.getLastNotificationResponse();
    if (last) open(last);
    const sub = Notifications.addNotificationResponseReceivedListener(open);
    return () => sub.remove();
  }, []);
}

Notifications.setNotificationHandler({
  handleNotification: async () => ({ shouldShowBanner: true, shouldShowList: true, shouldPlaySound: false, shouldSetBadge: false }),
});
