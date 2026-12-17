import * as DocumentPicker from "expo-document-picker";
import { Directory, File, Paths } from "expo-file-system";
import * as ImagePicker from "expo-image-picker";
import * as Sharing from "expo-sharing";
import { Platform } from "react-native";
import { API_URL, currentSession } from "./api";
import type { FileRef } from "./types";

/** A picked file ready for upload. On web the browser File is used; on native the local uri. */
export type Picked = { uri: string; name: string; type: string; file?: Blob };

export async function pickImage(camera: boolean): Promise<Picked | null> {
  const perm = camera ? await ImagePicker.requestCameraPermissionsAsync() : await ImagePicker.requestMediaLibraryPermissionsAsync();
  if (!perm.granted) return null;
  const opts: ImagePicker.ImagePickerOptions = { mediaTypes: ["images"], quality: 0.7 };
  const r = camera ? await ImagePicker.launchCameraAsync(opts) : await ImagePicker.launchImageLibraryAsync(opts);
  if (r.canceled || !r.assets[0]) return null;
  const a = r.assets[0];
  return { uri: a.uri, name: a.fileName ?? `photo-${Date.now()}.jpg`, type: a.mimeType ?? "image/jpeg", file: a.file };
}

export async function pickPdf(): Promise<Picked | null> {
  const r = await DocumentPicker.getDocumentAsync({ type: ["application/pdf", "image/*"], copyToCacheDirectory: true });
  if (r.canceled || !r.assets[0]) return null;
  const a = r.assets[0];
  return { uri: a.uri, name: a.name, type: a.mimeType ?? "application/pdf", file: a.file };
}

export function appendFile(form: FormData, field: string, p: Picked) {
  if (Platform.OS === "web" && p.file) form.append(field, p.file, p.name);
  else form.append(field, { uri: p.uri, name: p.name, type: p.type } as unknown as Blob);
}

/** Private files need the bearer token: download (native) or fetch to a blob (web), then open. */
export async function openPrivateFile(f: FileRef) {
  return openAuthorized(`/files/${f.id}`, `${f.id}-${f.fileName}`, f.contentType, f.fileName);
}

/** Any authorised API download (e.g. a report-card PDF). */
export async function openAuthorized(path: string, localName: string, mime: string, title: string) {
  const url = `${API_URL}/api/v1${path}`;
  const f = { fileName: title, contentType: mime };
  const headers = { Authorization: `Bearer ${currentSession()?.accessToken ?? ""}` };
  if (Platform.OS === "web") {
    const res = await fetch(url, { headers });
    if (!res.ok) throw new Error("Couldn't open the file.");
    window.open(URL.createObjectURL(await res.blob()), "_blank", "noopener");
    return;
  }
  const dir = new Directory(Paths.cache, "files");
  if (!dir.exists) dir.create({ intermediates: true });
  const file = await File.downloadFileAsync(url, new File(dir, localName), { headers, idempotent: true });
  await Sharing.shareAsync(file.uri, { mimeType: f.contentType, dialogTitle: f.fileName });
}
