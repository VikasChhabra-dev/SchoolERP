import { useQuery } from "@tanstack/react-query";
import { api } from "./api";
import type { CalendarView, ChildSummary, IdCard, Paged, StudentDashboard, StudentDetail, StudentListItem, TeacherDashboard } from "./types";

export const useChildren = (enabled = true) =>
  useQuery({ queryKey: ["children"], queryFn: () => api.get<ChildSummary[]>("/me/children"), enabled });

export const useStudentDashboard = (studentId?: string) =>
  useQuery({ queryKey: ["student-dashboard", studentId ?? "me"], queryFn: () => api.get<StudentDashboard>(`/me/student-dashboard${studentId ? `?studentId=${studentId}` : ""}`) });

export const useTeacherDashboard = () =>
  useQuery({ queryKey: ["teacher-dashboard"], queryFn: () => api.get<TeacherDashboard>("/me/teacher-dashboard") });

export const useRoster = (sectionId: string) =>
  useQuery({ queryKey: ["roster", sectionId], queryFn: () => api.get<Paged<StudentListItem>>(`/students?sectionId=${sectionId}&status=Active&pageSize=200`) });

export const useStudent = (id: string) => useQuery({ queryKey: ["student", id], queryFn: () => api.get<StudentDetail>(`/students/${id}`) });
export const useIdCard = (id: string) => useQuery({ queryKey: ["id-card", id], queryFn: () => api.get<IdCard>(`/students/${id}/id-card`) });

export function useCalendar(days = 120, studentId?: string) {
  const pad = (n: number) => String(n).padStart(2, "0");
  const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
  const from = new Date();
  const to = new Date(from.getTime() + days * 86_400_000);
  return useQuery({ queryKey: ["calendar", iso(from), days, studentId ?? ""],
    queryFn: () => api.get<CalendarView>(`/calendar/academic?from=${iso(from)}&to=${iso(to)}${studentId ? `&studentId=${studentId}` : ""}`) });
}
