import { Stack } from "expo-router";
import { useEffect } from "react";
import { registerForPush, useNotificationTaps } from "@/lib/push";

/** Signed-in area: role tab groups plus shared detail screens with a native header. */
export default function AppLayout() {
  useEffect(() => { void registerForPush(); }, []);
  useNotificationTaps();
  return (
    <Stack screenOptions={{ headerBackButtonDisplayMode: "minimal" }}>
      <Stack.Screen name="index" options={{ headerShown: false }} />
      <Stack.Screen name="student" options={{ headerShown: false }} />
      <Stack.Screen name="parent" options={{ headerShown: false }} />
      <Stack.Screen name="teacher" options={{ headerShown: false }} />
    </Stack>
  );
}
