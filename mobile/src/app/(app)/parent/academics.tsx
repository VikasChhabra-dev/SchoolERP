import { ChildSwitcher } from "@/components/child-switcher";
import { Loading } from "@/components/ui";
import { useChild } from "@/lib/child";
import { AcademicsScreen } from "@/screens/common";

export default function ParentAcademics() {
  const { child, loading } = useChild();
  if (loading || !child) return loading ? <Loading /> : <ChildSwitcher />;
  return <AcademicsScreen key={child.studentId} studentId={child.studentId} header={<ChildSwitcher />} />;
}
