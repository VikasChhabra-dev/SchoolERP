import { useStudentDashboard } from "@/lib/queries";
import { StudentAttendanceScreen } from "@/screens/attendance";

export default function StudentAttendance() {
  const me = useStudentDashboard();
  return <StudentAttendanceScreen studentId={me.data?.studentId} />;
}
