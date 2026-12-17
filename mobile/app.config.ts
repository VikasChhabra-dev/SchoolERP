import type { ExpoConfig } from "expo/config";

/**
 * One codebase, four store apps. Set APP_VARIANT at build time:
 *   all (default) · student · parent · teacher
 * Each variant gets its own name, bundle id and allowed roles (EXPO_PUBLIC_APP_VARIANT is read by the app).
 */
const variant = (process.env.APP_VARIANT ?? "all") as "all" | "student" | "parent" | "teacher";
const names = { all: "SchoolERP", student: "SchoolERP Student", parent: "SchoolERP Parent", teacher: "SchoolERP Teacher" };
const suffix = variant === "all" ? "" : `.${variant}`;

const config: ExpoConfig = {
  name: names[variant],
  slug: "schoolerp",
  version: "1.0.0",
  orientation: "portrait",
  icon: "./assets/images/icon.png",
  scheme: "schoolerp",
  userInterfaceStyle: "automatic",
  ios: {
    bundleIdentifier: `in.schoolerp.app${suffix}`,
    supportsTablet: true,
    icon: "./assets/expo.icon",
  },
  android: {
    package: `in.schoolerp.app${suffix}`,
    // FCM: download google-services.json from Firebase and point to it (kept out of git).
    googleServicesFile: process.env.GOOGLE_SERVICES_JSON,
    adaptiveIcon: {
      backgroundColor: "#2563EB",
      foregroundImage: "./assets/images/android-icon-foreground.png",
      backgroundImage: "./assets/images/android-icon-background.png",
      monochromeImage: "./assets/images/android-icon-monochrome.png",
    },
    predictiveBackGestureEnabled: false,
  },
  web: { bundler: "metro", output: "single", favicon: "./assets/images/favicon.png" },
  plugins: [
    "expo-router",
    ["expo-splash-screen", { backgroundColor: "#2563EB", image: "./assets/images/splash-icon.png", imageWidth: 76 }],
    "expo-secure-store",
    "expo-localization",
    ["expo-notifications", { color: "#2563EB" }],
    // Staff check-in can be limited to the campus; location is asked only when the school turns that on.
    ["expo-image-picker", { photosPermission: "Attach photos of your homework.", cameraPermission: "Take a photo of your homework." }],
    ["expo-location", { locationWhenInUsePermission: "Your school checks that you are on campus when you check in." }],
  ],
  experiments: { typedRoutes: true, reactCompiler: true },
  // Push goes through Expo's push service (FCM / APNs underneath); it needs the EAS project id. Not a secret.
  extra: { variant, eas: { projectId: process.env.EAS_PROJECT_ID } },
};

export default config;
