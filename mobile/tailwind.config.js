/** Design tokens shared with the admin website (spec §23). */
/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ["./src/**/*.{ts,tsx}"],
  darkMode: "class",
  presets: [require("nativewind/preset")],
  theme: {
    extend: {
      colors: {
        primary: { 50: "#EFF6FF", 100: "#DBEAFE", 500: "#3B82F6", 600: "#2563EB", 700: "#1D4ED8" },
        secondary: { 50: "#F0FDFA", 600: "#0D9488", 700: "#0F766E" },
        canvas: "#F8FAFC",
        ink: "#0F172A",
      },
    },
  },
  plugins: [],
};
