import { ChildSwitcher } from "@/components/child-switcher";
import { Empty, Loading, Screen } from "@/components/ui";
import { useI18n } from "@/lib/i18n";
import { CommunicationCard } from "@/screens/communication";
import { useChild } from "@/lib/child";
import { StudentHome } from "@/screens/student-home";

export default function ParentHome() {
  const { child, loading } = useChild();
  const { t } = useI18n();
  if (loading) return <Loading />;
  if (!child) return <Screen><Empty title={t("noChildYet")} /><CommunicationCard /></Screen>;
  return <StudentHome key={child.studentId} studentId={child.studentId} header={<ChildSwitcher />} />;
}
