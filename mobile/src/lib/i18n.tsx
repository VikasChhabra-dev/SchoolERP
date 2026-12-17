import { getLocales } from "expo-localization";
import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { KEYS, storage } from "./storage";

/** App strings in English and Hindi (spec §17). Add a language by adding a dictionary with the same keys. */
const en = {
  timetable: "Timetable", todaysTimetable: "Today's timetable", todaysClasses: "Today's classes", noClassesToday: "No classes today.", noSchoolToday: "No school on this day.",
  noTimetable: "The timetable hasn't been published yet.", freePeriod: "Free period", cover: "Cover", coverFor: "Covering for", coveredBy: "Covered by", nowLabel: "Now", nextLabel: "Next",
  shortDay: "Short day", previousWeek: "Previous week", nextWeek: "Next week", examPaper: "Exam", exam: "Exams", feeDueKind: "Fee",
  // library & transport (Phase 13)
  library: "Library", booksOut: "Books on loan", noBooksOut: "No library books right now.", overdueDays: "days overdue", renew: "Renew", renewed: "Renewed",
  reserve: "Reserve", reserved: "Reserved", cancelReservation: "Cancel reservation", readyToCollect: "Ready to collect", waitingPosition: "Waiting · #", keptUntil: "Kept until",
  libraryFines: "Fines", fineDue: "Fine due", searchBooks: "Search books", onShelf: "on the shelf", noneOnShelf: "All copies out", referenceBook: "Reference only",
  borrowHistory: "Returned", booksLimit: "books at a time", loanPeriod: "days per loan", findBook: "Find a book",
  transport: "Transport", schoolBus: "School bus", noTransport: "Doesn't use school transport.", route: "Route", stop: "Stop", pickup: "Pickup", drop: "Drop",
  direction_Both: "Both ways", direction_Pickup: "Morning pickup only", direction_Drop: "Afternoon drop only", driver: "Driver", attendant: "Attendant", 
  busLive: "Bus is on the way", busLastSeen: "Bus last seen", busNotTracked: "Live location isn't available for this bus.", away: "away", minutesAway: "min away",
  nearStop: "near", allStops: "All stops", yourStop: "Your stop", openMap: "Open in Maps", monthlyFee: "Monthly fee", fromDateLabel: "From", vehicle: "Vehicle",
  // communication (Phase 12)
  inbox: "Notifications", notices: "Notices", messages: "Messages", meetings: "Meetings", noNotifications: "You're all caught up.", markAllRead: "Mark all read",
  noNotices: "No notices yet.", circular: "Circular", urgent: "Urgent", acknowledge: "I have read this", acknowledged: "Acknowledged", pleaseAcknowledge: "Please acknowledge",
  aboutChild: "About", newMessage: "New message", noThreads: "No conversations yet.", writeTo: "Write to",
  messageLabel: "Message", typeLabel: "Type", cat_General: "General", cat_Request: "Request", cat_Complaint: "Complaint", send: "Send",
  replyPlaceholder: "Write a reply", resolved: "Resolved", markResolved: "Mark resolved", reopen: "Reopen", seen: "Seen", attach: "Attach",
  photo: "Photo", pdf: "PDF", searchParents: "Search a student or parent", noContacts: "No one to write to.", upcomingMeetings: "Upcoming", pastMeetings: "Past",
  requestMeeting: "Ask for a meeting", noMeetings: "No meetings.", withTeacher: "with", confirm: "Confirm", otherTime: "Other time", decline: "Decline", cancelMeeting: "Cancel meeting",
  addNotes: "Add notes", meetingNotes: "Meeting notes", newTime: "New time (dd-mm-yyyy hh:mm)", when: "When (dd-mm-yyyy hh:mm)", mode: "How", agenda: "What about",
  mode_InPerson: "In person", mode_Phone: "Phone", mode_Video: "Video call", length: "Length", minutes: "min", chooseTeacher: "Choose a teacher", chooseParent: "Choose a parent",
  mtg_Requested: "Requested", mtg_Confirmed: "Confirmed", mtg_Declined: "Declined", mtg_Cancelled: "Cancelled", mtg_Done: "Done", yourReply: "Your reply",
  schoolUpdates: "School updates", unreadNotices: "new notices", unreadMessages: "unread messages", meetingsAwaiting: "meetings need your reply", allCaughtUp: "No new notices or messages.",
  invalidDate: "Enter the date as dd-mm-yyyy hh:mm, e.g. 15-12-2026 16:00.", noChildYet: "No child is linked to your login yet. Ask the school office.",
  appName: "SchoolERP",
  // auth
  signIn: "Sign in", signInSubtitle: "Use your school code with your mobile number, email or admission number.",
  schoolCode: "School code", identifier: "Mobile, email or admission no.", password: "Password",
  forgotPassword: "Forgot password / first-time setup", useOtp: "Sign in with a one-time code", usePassword: "Sign in with password",
  sendCode: "Send code", code: "6-digit code", codeSent: "If the account exists, a code has been sent.", verify: "Verify",
  newPassword: "New password", setPassword: "Set password", passwordRules: "At least 8 characters with a letter and a digit.",
  passwordSet: "Password set. You can sign in now.", backToSignIn: "Back to sign in", required: "Required",
  twoFactorTitle: "Two-step verification", twoFactorHint: "Open your authenticator app and enter the 6-digit code for this school.",
  recoveryHint: "Enter one of the recovery codes you saved. Each code works once.", recoveryCode: "Recovery code",
  useRecovery: "Use a recovery code", useAuthenticator: "Use the authenticator app",
  lostPhone: "Lost your phone and codes? Ask the school administrator to reset two-step verification.",
  twoFactorSetupWeb: "Your school requires two-step verification for your account. Set it up on the school website (Account security), then sign in here again.",
  // tabs
  home: "Home", attendance: "Attendance", homework: "Homework", academics: "Academics", profile: "Profile", fees: "Fees", classes: "Classes",
  // dashboards
  goodMorning: "Good morning", goodAfternoon: "Good afternoon", goodEvening: "Good evening",
  todayHoliday: "Today is a holiday", roll: "Roll", admissionNo: "Adm. no.", classTeacher: "Class teacher", notAssigned: "Not assigned",
  session: "Session", workingDays: "Working days", schoolDaysSoFar: "school days so far", of: "of",
  upcoming: "Coming up", noUpcoming: "No holidays or events in the next few weeks.", holiday: "Holiday", event: "Event",
  subjects: "Subjects", periodsWeek: "periods/week", teacher: "Teacher", seeAll: "See all", calendar: "Academic calendar",
  myClasses: "My classes", students: "Students", periods: "Periods/week", classTeacherBadge: "Class teacher",
  noClasses: "No classes are assigned to you yet. Ask the school office.", idCard: "ID card", children: "Children", switchChild: "Switch child",
  noChildren: "No children are linked to your account yet. Please contact the school office.",
  comingTitle: "Arriving in phase", comingBody: "This section switches on automatically when your school starts using it.",
  attendanceSoon: "Attendance, monthly calendar and late arrivals", homeworkSoon: "Homework, submissions and teacher feedback",
  examsSoon: "Exam schedule, marks and report cards", feesSoon: "Fee dues, online payment and receipts",
  timetableSoon: "Today's timetable", announcementsSoon: "School announcements and circulars",
  // roster & student
  roster: "Class list", search: "Search", parent: "Parent", call: "Call", dob: "Date of birth", bloodGroup: "Blood group", address: "Address",
  // profile
  language: "Language", theme: "Appearance", system: "System", light: "Light", dark: "Dark", changePassword: "Change password",
  currentPassword: "Current password", signOut: "Sign out", switchRole: "Switch app", role_Student: "Student", role_Parent: "Parent", role_Teacher: "Teacher",
  passwordChanged: "Password changed. Please sign in again.", notifications: "Notifications", notificationsOn: "On", notificationsOff: "Off",
  school: "School", version: "Version",
  // generic
  retry: "Retry", loading: "Loading…", error: "Something went wrong.", save: "Save", cancel: "Cancel", close: "Close",
  noAccess: "This app is for students, parents and teachers. Please use the admin website.", validTill: "Valid till",
  scanToVerify: "Scan to verify",
  // attendance
  att_Present: "Present", att_Absent: "Absent", att_Late: "Late", att_Leave: "Leave", att_HalfDay: "Half day", att_Holiday: "Holiday",
  attShort_Present: "P", attShort_Absent: "A", attShort_Late: "LT", attShort_Leave: "LV", attShort_HalfDay: "HD", attShort_Holiday: "H",
  today: "Today", notMarkedYet: "Not marked yet", thisMonth: "This month", thisSession: "This session", daysMarked: "days marked",
  belowThreshold: "Below the required {n}% attendance", attendanceToday: "Attendance today", markAttendance: "Mark attendance",
  marked: "Marked", notMarked: "Not marked", allPresent: "All present", submit: "Submit", saveChanges: "Save changes", saved: "Saved",
  tapToChange: "Tap a student to change: P → A → LT → HD → LV", reasonForChange: "Reason for change", reasonHint: "Needed because the register was already submitted",
  leaveRequests: "Leave requests", applyLeave: "Apply for leave", noLeaveRequests: "No leave requests.", approve: "Approve", reject: "Reject",
  rejectReason: "Reason for rejecting", leave_Pending: "Pending", leave_Approved: "Approved", leave_Rejected: "Rejected", leave_Cancelled: "Cancelled",
  from: "From", to: "To", reason: "Reason", pickDates: "Tap the first and last day", schoolDays: "school days", cancelRequest: "Cancel request",
  mark: "Mark", requests: "Requests", me: "Me", checkIn: "Check in", checkOut: "Check out", checkedIn: "In", checkedOut: "Out",
  notCheckedIn: "Not checked in", officeMarks: "The office marks staff attendance.", leaveBalance: "Leave balance", myApplications: "My applications",
  leaveType: "Leave type", halfDay: "Half day", available: "available", noLimit: "No limit", onLeaveToday: "On leave today",
  needLocation: "Location is needed to check in from campus.", sent: "Sent", nothingToMark: "No registers for you to mark today.",
  pendingReview: "waiting for your approval", locationDenied: "Location permission was not given.",
  // homework
  hw_todo: "To do", hw_overdue: "Overdue", hw_submitted: "Submitted", hw_checked: "Checked", due: "Due", dueToday: "Due today",
  hwStatus_Pending: "To do", hwStatus_Submitted: "Submitted", hwStatus_Late: "Submitted late", hwStatus_Evaluated: "Checked", hwStatus_Returned: "Redo",
  noHomework: "Nothing here. Well done!", instructions: "Instructions", attachments: "Attachments", yourWork: "Your work", writeAnswer: "Write your answer (optional if you attach files)",
  addPhoto: "Photo", takePhoto: "Camera", addPdf: "PDF", submitWork: "Submit", resubmit: "Submit again", marks: "Marks", feedback: "Feedback", teacherNote: "Teacher's note",
  doneInNotebook: "Do this in your notebook. Your teacher checks it in class.", lateAllowed: "Late work is accepted but marked late.", noLate: "Late work isn't accepted.",
  submittedAt: "Submitted", by: "by", toCheck: "to check", setHomework: "Set homework", subject: "Subject", sections: "Sections", title: "Title",
  submitOnline: "Students submit online", acceptLate: "Accept late work", maxMarks: "Maximum marks (optional)", dueOn: "Due on", dueTime: "Due time",
  markChecked: "Mark as checked", returnRedo: "Return for redo", notebookCheck: "Notebook check", whoDidIt: "Untick students who didn't do it", saveCheck: "Save check",
  dueThisWeek: "due this week", homeworkTitle: "Homework", studyMaterial: "Study material", noMaterial: "No study material shared yet.", openLink: "Open link",
  photosPermission: "Allow photo access to attach your homework.", next3: "Coming up", allWork: "All",
  // exams
  // fees & payslips
  paymentsSoon: "Pay online (UPI, cards, net banking)", feeDues: "Fee dues", outstanding: "Outstanding", overdueAmount: "Overdue", nextDue: "Next due",
  lastPayment: "Last payment", allPaid: "All fees paid. Thank you!", installments: "Installments", payments: "Payments", receipt: "Receipt",
  noPayments: "No payments yet.", fee: "Fee", concession: "Concession", lateFee: "Late fee", paid: "Paid", balance: "Balance",
  feeStatus_Unpaid: "Due", feeStatus_PartiallyPaid: "Part paid", feeStatus_Paid: "Paid", feeStatus_Waived: "Waived",
  feeStatus_Cancelled: "Cancelled", feeStatus_CarriedForward: "Moved to next session", overdueTag: "Overdue", payAtOffice: "Some fees are overdue. Pay online below or at the school office.",
  payOnline: "Pay online", payChoose: "Choose what to pay", payTotal: "Total", payNow: "Pay {amount}", payTest: "Test mode — no real money moves.",
  payNothing: "Choose at least one installment.", payOff: "Online payment isn't switched on yet. Please pay at the school office.", payOpening: "Opening secure checkout…",
  payChecking: "Confirming your payment…", paySuccess: "Payment received", payFailed: "Payment didn't go through", payPendingNote: "We haven't heard back from the bank yet. It usually settles within a few minutes — pull down to refresh. You won't be charged twice.",
  payReview: "These dues were already paid, so the school will contact you about the extra amount.", payDownload: "Download receipt", payAgain: "Try again", payRecent: "Recent online payments",
  payLateNote: "Includes late fee up to today.", payStatus_Initiated: "Not completed", payStatus_Pending: "Pending", payStatus_Success: "Paid", payStatus_Failed: "Failed", payStatus_Cancelled: "Expired",
  payStatus_Refunded: "Refunded", payStatus_PartiallyRefunded: "Part refunded", payReturning: "Returning to the app…",
  receiptCancelled: "Cancelled", refunded: "Refunded", concessions: "Concessions", myPayslips: "My payslips", noPayslips: "No payslips yet.",
  netPay: "Net pay", gross: "Gross", deductions: "Deductions", superseded: "Replaced by a revised payslip", notPaidYet: "Not paid yet",
  exams: "Exams", dateSheet: "Date sheet", noUpcomingExams: "No exams scheduled.", results: "Results", noResults: "No results published yet.", reportCard: "Report card",
  sessionResult: "Session result so far", total: "Total", percentage: "Percentage", grade: "Grade", result: "Result", pass: "Pass", needsImprovement: "Needs improvement",
  classRank: "Class rank", attendanceDays: "Attendance", classTeacherRemarks: "Class teacher", principalRemarks: "Principal", downloadPdf: "Download PDF",
  absentShort: "Absent", exempt: "Exempt", classHighest: "Class highest", marksEntry: "Marks entry", marksToEnter: "marks sheets due (exam already held)",
  entered: "entered", saveDraft: "Save draft", submitForApproval: "Submit for approval", returned: "Returned", status_Draft: "Draft", status_Submitted: "Waiting for approval",
  status_Approved: "Approved", status_Published: "Published", nextExam: "Next exam", latestResult: "Latest result", noSheets: "No marks sheets for you right now.",
  theory: "Theory", practical: "Practical", outOf: "out of", passMarks: "Pass", remarks: "Remarks",
};

type Dict = Record<keyof typeof en, string>;

const hi: Dict = {
  timetable: "समय सारणी", todaysTimetable: "आज की समय सारणी", todaysClasses: "आज की कक्षाएँ", noClassesToday: "आज कोई कक्षा नहीं।", noSchoolToday: "इस दिन विद्यालय बंद है।",
  noTimetable: "समय सारणी अभी प्रकाशित नहीं हुई है।", freePeriod: "खाली पीरियड", cover: "बदले में", coverFor: "इनके बदले", coveredBy: "बदले में", nowLabel: "अभी", nextLabel: "अगला",
  shortDay: "छोटा दिन", previousWeek: "पिछला सप्ताह", nextWeek: "अगला सप्ताह", examPaper: "परीक्षा", exam: "परीक्षाएँ", feeDueKind: "शुल्क",
  library: "पुस्तकालय", booksOut: "ली गई पुस्तकें", noBooksOut: "अभी कोई पुस्तक नहीं ली है।", overdueDays: "दिन देर", renew: "अवधि बढ़ाएँ", renewed: "अवधि बढ़ाई गई",
  reserve: "आरक्षित करें", reserved: "आरक्षित", cancelReservation: "आरक्षण रद्द करें", readyToCollect: "ले जाने के लिए तैयार", waitingPosition: "प्रतीक्षा · #", keptUntil: "तक रखी है",
  libraryFines: "जुर्माना", fineDue: "बकाया जुर्माना", searchBooks: "पुस्तक खोजें", onShelf: "उपलब्ध", noneOnShelf: "सभी प्रतियाँ दी जा चुकी हैं", referenceBook: "केवल संदर्भ",
  borrowHistory: "लौटाई गई", booksLimit: "पुस्तकें एक बार में", loanPeriod: "दिन प्रति पुस्तक", findBook: "पुस्तक खोजें",
  transport: "परिवहन", schoolBus: "स्कूल बस", noTransport: "विद्यालय परिवहन का उपयोग नहीं करता/करती।", route: "मार्ग", stop: "स्टॉप", pickup: "लेने का समय", drop: "छोड़ने का समय",
  direction_Both: "दोनों ओर", direction_Pickup: "केवल सुबह लेना", direction_Drop: "केवल दोपहर छोड़ना", driver: "चालक", attendant: "सहायक", 
  busLive: "बस रास्ते में है", busLastSeen: "बस आखिरी बार", busNotTracked: "इस बस की लाइव स्थिति उपलब्ध नहीं है।", away: "दूर", minutesAway: "मिनट दूर",
  nearStop: "के पास", allStops: "सभी स्टॉप", yourStop: "आपका स्टॉप", openMap: "मानचित्र में खोलें", monthlyFee: "मासिक शुल्क", fromDateLabel: "से", vehicle: "वाहन",
  inbox: "सूचनाएँ", notices: "सूचनाएँ व परिपत्र", messages: "संदेश", meetings: "मुलाकातें", noNotifications: "कोई नई सूचना नहीं।", markAllRead: "सब पढ़ा हुआ करें",
  noNotices: "अभी कोई सूचना नहीं।", circular: "परिपत्र", urgent: "अत्यावश्यक", acknowledge: "मैंने पढ़ लिया", acknowledged: "पावती दी", pleaseAcknowledge: "कृपया पावती दें",
  aboutChild: "बच्चा", newMessage: "नया संदेश", noThreads: "अभी कोई बातचीत नहीं।", writeTo: "किसे लिखें",
  messageLabel: "संदेश", typeLabel: "प्रकार", cat_General: "सामान्य", cat_Request: "अनुरोध", cat_Complaint: "शिकायत", send: "भेजें",
  replyPlaceholder: "जवाब लिखें", resolved: "हल हो गया", markResolved: "हल हुआ चिह्नित करें", reopen: "फिर खोलें", seen: "देखा गया", attach: "संलग्न करें",
  photo: "फ़ोटो", pdf: "PDF", searchParents: "छात्र या अभिभावक खोजें", noContacts: "लिखने के लिए कोई नहीं।", upcomingMeetings: "आगामी", pastMeetings: "पिछली",
  requestMeeting: "मुलाकात का अनुरोध", noMeetings: "कोई मुलाकात नहीं।", withTeacher: "के साथ", confirm: "पुष्टि करें", otherTime: "दूसरा समय", decline: "अस्वीकार", cancelMeeting: "मुलाकात रद्द करें",
  addNotes: "सारांश जोड़ें", meetingNotes: "मुलाकात का सारांश", newTime: "नया समय (dd-mm-yyyy hh:mm)", when: "कब (dd-mm-yyyy hh:mm)", mode: "कैसे", agenda: "किस बारे में",
  mode_InPerson: "आमने-सामने", mode_Phone: "फ़ोन", mode_Video: "वीडियो कॉल", length: "अवधि", minutes: "मिनट", chooseTeacher: "शिक्षक चुनें", chooseParent: "अभिभावक चुनें",
  mtg_Requested: "अनुरोधित", mtg_Confirmed: "तय", mtg_Declined: "अस्वीकृत", mtg_Cancelled: "रद्द", mtg_Done: "हो गई", yourReply: "आपका जवाब",
  schoolUpdates: "विद्यालय की खबरें", unreadNotices: "नई सूचनाएँ", unreadMessages: "अपठित संदेश", meetingsAwaiting: "मुलाकातों पर आपका जवाब चाहिए", allCaughtUp: "कोई नई सूचना या संदेश नहीं।",
  invalidDate: "तारीख dd-mm-yyyy hh:mm में लिखें, जैसे 15-12-2026 16:00।", noChildYet: "आपके लॉगिन से अभी कोई बच्चा नहीं जुड़ा है। विद्यालय कार्यालय से संपर्क करें।",
  appName: "SchoolERP",
  signIn: "साइन इन करें", signInSubtitle: "अपने विद्यालय कोड के साथ मोबाइल नंबर, ईमेल या प्रवेश संख्या दर्ज करें।",
  schoolCode: "विद्यालय कोड", identifier: "मोबाइल, ईमेल या प्रवेश संख्या", password: "पासवर्ड",
  forgotPassword: "पासवर्ड भूल गए / पहली बार सेटअप", useOtp: "वन-टाइम कोड से साइन इन करें", usePassword: "पासवर्ड से साइन इन करें",
  sendCode: "कोड भेजें", code: "6 अंकों का कोड", codeSent: "यदि खाता मौजूद है, तो कोड भेज दिया गया है।", verify: "सत्यापित करें",
  newPassword: "नया पासवर्ड", setPassword: "पासवर्ड सेट करें", passwordRules: "कम से कम 8 अक्षर, जिनमें एक अक्षर और एक अंक हो।",
  passwordSet: "पासवर्ड सेट हो गया। अब साइन इन करें।", backToSignIn: "साइन इन पर वापस जाएँ", required: "आवश्यक",
  twoFactorTitle: "दो-चरणीय सत्यापन", twoFactorHint: "अपना ऑथेंटिकेटर ऐप खोलें और इस विद्यालय का 6 अंकों का कोड दर्ज करें।",
  recoveryHint: "सहेजे गए रिकवरी कोड में से एक दर्ज करें। हर कोड एक ही बार काम करता है।", recoveryCode: "रिकवरी कोड",
  useRecovery: "रिकवरी कोड का उपयोग करें", useAuthenticator: "ऑथेंटिकेटर ऐप का उपयोग करें",
  lostPhone: "फ़ोन और कोड खो गए? विद्यालय प्रशासक से दो-चरणीय सत्यापन रीसेट करवाएँ।",
  twoFactorSetupWeb: "आपके विद्यालय ने आपके खाते के लिए दो-चरणीय सत्यापन अनिवार्य किया है। इसे विद्यालय की वेबसाइट (खाता सुरक्षा) पर सेट करें, फिर यहाँ दोबारा साइन इन करें।",
  home: "होम", attendance: "उपस्थिति", homework: "गृहकार्य", academics: "शैक्षणिक", profile: "प्रोफ़ाइल", fees: "शुल्क", classes: "कक्षाएँ",
  goodMorning: "सुप्रभात", goodAfternoon: "नमस्कार", goodEvening: "शुभ संध्या",
  todayHoliday: "आज अवकाश है", roll: "रोल", admissionNo: "प्रवेश सं.", classTeacher: "कक्षा अध्यापक", notAssigned: "निर्धारित नहीं",
  session: "सत्र", workingDays: "कार्य दिवस", schoolDaysSoFar: "विद्यालय दिवस अब तक", of: "में से",
  upcoming: "आगामी", noUpcoming: "अगले कुछ सप्ताहों में कोई अवकाश या कार्यक्रम नहीं।", holiday: "अवकाश", event: "कार्यक्रम",
  subjects: "विषय", periodsWeek: "कालांश/सप्ताह", teacher: "अध्यापक", seeAll: "सभी देखें", calendar: "शैक्षणिक कैलेंडर",
  myClasses: "मेरी कक्षाएँ", students: "छात्र", periods: "कालांश/सप्ताह", classTeacherBadge: "कक्षा अध्यापक",
  noClasses: "अभी आपको कोई कक्षा नहीं दी गई है। विद्यालय कार्यालय से संपर्क करें।", idCard: "पहचान पत्र", children: "बच्चे", switchChild: "बच्चा बदलें",
  noChildren: "आपके खाते से अभी कोई बच्चा जुड़ा नहीं है। कृपया विद्यालय कार्यालय से संपर्क करें।",
  comingTitle: "आगामी चरण", comingBody: "जब आपका विद्यालय इसका उपयोग शुरू करेगा, यह भाग अपने आप चालू हो जाएगा।",
  attendanceSoon: "उपस्थिति, मासिक कैलेंडर और देर से आना", homeworkSoon: "गृहकार्य, जमा करना और अध्यापक की टिप्पणी",
  examsSoon: "परीक्षा कार्यक्रम, अंक और रिपोर्ट कार्ड", feesSoon: "बकाया शुल्क, ऑनलाइन भुगतान और रसीदें",
  timetableSoon: "आज की समय-सारणी", announcementsSoon: "विद्यालय की सूचनाएँ और परिपत्र",
  roster: "कक्षा सूची", search: "खोजें", parent: "अभिभावक", call: "कॉल करें", dob: "जन्म तिथि", bloodGroup: "रक्त समूह", address: "पता",
  language: "भाषा", theme: "रूप", system: "सिस्टम", light: "हल्का", dark: "गहरा", changePassword: "पासवर्ड बदलें",
  currentPassword: "वर्तमान पासवर्ड", signOut: "साइन आउट", switchRole: "ऐप बदलें", role_Student: "छात्र", role_Parent: "अभिभावक", role_Teacher: "अध्यापक",
  passwordChanged: "पासवर्ड बदल गया। कृपया फिर से साइन इन करें।", notifications: "सूचनाएँ", notificationsOn: "चालू", notificationsOff: "बंद",
  school: "विद्यालय", version: "संस्करण",
  retry: "पुनः प्रयास करें", loading: "लोड हो रहा है…", error: "कुछ गलत हो गया।", save: "सहेजें", cancel: "रद्द करें", close: "बंद करें",
  noAccess: "यह ऐप छात्रों, अभिभावकों और अध्यापकों के लिए है। कृपया एडमिन वेबसाइट का उपयोग करें।", validTill: "वैध तिथि",
  scanToVerify: "सत्यापन हेतु स्कैन करें",
  att_Present: "उपस्थित", att_Absent: "अनुपस्थित", att_Late: "देर से", att_Leave: "अवकाश", att_HalfDay: "आधा दिन", att_Holiday: "छुट्टी",
  attShort_Present: "उ", attShort_Absent: "अ", attShort_Late: "दे", attShort_Leave: "अव", attShort_HalfDay: "आधा", attShort_Holiday: "छु",
  today: "आज", notMarkedYet: "अभी दर्ज नहीं", thisMonth: "इस माह", thisSession: "इस सत्र", daysMarked: "दिन दर्ज",
  belowThreshold: "आवश्यक {n}% उपस्थिति से कम", attendanceToday: "आज की उपस्थिति", markAttendance: "उपस्थिति दर्ज करें",
  marked: "दर्ज", notMarked: "दर्ज नहीं", allPresent: "सभी उपस्थित", submit: "जमा करें", saveChanges: "बदलाव सहेजें", saved: "सहेजा गया",
  tapToChange: "बदलने के लिए छात्र पर टैप करें: उ → अ → दे → आधा → अव", reasonForChange: "बदलाव का कारण", reasonHint: "आवश्यक, क्योंकि रजिस्टर पहले जमा हो चुका है",
  leaveRequests: "अवकाश अनुरोध", applyLeave: "अवकाश हेतु आवेदन", noLeaveRequests: "कोई अवकाश अनुरोध नहीं।", approve: "स्वीकृत करें", reject: "अस्वीकार करें",
  rejectReason: "अस्वीकार करने का कारण", leave_Pending: "लंबित", leave_Approved: "स्वीकृत", leave_Rejected: "अस्वीकृत", leave_Cancelled: "रद्द",
  from: "से", to: "तक", reason: "कारण", pickDates: "पहले और अंतिम दिन पर टैप करें", schoolDays: "विद्यालय दिवस", cancelRequest: "अनुरोध रद्द करें",
  mark: "दर्ज करें", requests: "अनुरोध", me: "मेरा", checkIn: "चेक इन", checkOut: "चेक आउट", checkedIn: "आगमन", checkedOut: "प्रस्थान",
  notCheckedIn: "चेक इन नहीं किया", officeMarks: "कर्मचारी उपस्थिति कार्यालय दर्ज करता है।", leaveBalance: "अवकाश शेष", myApplications: "मेरे आवेदन",
  leaveType: "अवकाश का प्रकार", halfDay: "आधा दिन", available: "उपलब्ध", noLimit: "कोई सीमा नहीं", onLeaveToday: "आज अवकाश पर",
  needLocation: "परिसर से चेक इन के लिए स्थान आवश्यक है।", sent: "भेजा गया", nothingToMark: "आज आपके लिए दर्ज करने हेतु कोई रजिस्टर नहीं।",
  pendingReview: "आपकी स्वीकृति की प्रतीक्षा में", locationDenied: "स्थान की अनुमति नहीं दी गई।",
  hw_todo: "करना है", hw_overdue: "समय निकल गया", hw_submitted: "जमा किया", hw_checked: "जाँचा गया", due: "अंतिम तिथि", dueToday: "आज जमा करना है",
  hwStatus_Pending: "करना है", hwStatus_Submitted: "जमा किया", hwStatus_Late: "देर से जमा", hwStatus_Evaluated: "जाँचा गया", hwStatus_Returned: "फिर से करें",
  noHomework: "यहाँ कुछ नहीं। बहुत बढ़िया!", instructions: "निर्देश", attachments: "संलग्न फ़ाइलें", yourWork: "आपका कार्य", writeAnswer: "अपना उत्तर लिखें (फ़ाइल जोड़ने पर वैकल्पिक)",
  addPhoto: "फ़ोटो", takePhoto: "कैमरा", addPdf: "PDF", submitWork: "जमा करें", resubmit: "फिर से जमा करें", marks: "अंक", feedback: "टिप्पणी", teacherNote: "अध्यापक की टिप्पणी",
  doneInNotebook: "यह कार्य कॉपी में करें। अध्यापक कक्षा में जाँचेंगे।", lateAllowed: "देर से जमा स्वीकार है, पर देर से दर्ज होगा।", noLate: "देर से जमा स्वीकार नहीं है।",
  submittedAt: "जमा किया", by: "द्वारा", toCheck: "जाँचने हेतु", setHomework: "गृहकार्य दें", subject: "विषय", sections: "वर्ग", title: "शीर्षक",
  submitOnline: "छात्र ऑनलाइन जमा करें", acceptLate: "देर से जमा स्वीकार करें", maxMarks: "अधिकतम अंक (वैकल्पिक)", dueOn: "अंतिम तिथि", dueTime: "समय",
  markChecked: "जाँचा गया चिह्नित करें", returnRedo: "फिर से करने हेतु लौटाएँ", notebookCheck: "कॉपी जाँच", whoDidIt: "जिन्होंने नहीं किया उनका चिह्न हटाएँ", saveCheck: "जाँच सहेजें",
  dueThisWeek: "इस सप्ताह जमा", homeworkTitle: "गृहकार्य", studyMaterial: "अध्ययन सामग्री", noMaterial: "अभी कोई अध्ययन सामग्री साझा नहीं की गई।", openLink: "लिंक खोलें",
  photosPermission: "गृहकार्य जोड़ने के लिए फ़ोटो की अनुमति दें।", next3: "आगामी", allWork: "सभी",
  paymentsSoon: "ऑनलाइन भुगतान (UPI, कार्ड, नेट बैंकिंग)", feeDues: "शुल्क बकाया", outstanding: "बकाया", overdueAmount: "देय तिथि निकल चुकी", nextDue: "अगली किस्त",
  lastPayment: "पिछला भुगतान", allPaid: "सारा शुल्क जमा है। धन्यवाद!", installments: "किस्तें", payments: "भुगतान", receipt: "रसीद",
  noPayments: "अभी कोई भुगतान नहीं।", fee: "शुल्क", concession: "छूट", lateFee: "विलंब शुल्क", paid: "जमा", balance: "शेष",
  feeStatus_Unpaid: "देय", feeStatus_PartiallyPaid: "आंशिक जमा", feeStatus_Paid: "जमा", feeStatus_Waived: "माफ़",
  feeStatus_Cancelled: "रद्द", feeStatus_CarriedForward: "अगले सत्र में स्थानांतरित", overdueTag: "विलंबित", payAtOffice: "कुछ शुल्क विलंबित है। नीचे ऑनलाइन या विद्यालय कार्यालय में जमा करें।",
  payOnline: "ऑनलाइन भुगतान", payChoose: "क्या भुगतान करना है चुनें", payTotal: "कुल", payNow: "{amount} भुगतान करें", payTest: "परीक्षण मोड — असली पैसा नहीं कटेगा।",
  payNothing: "कम से कम एक किस्त चुनें।", payOff: "ऑनलाइन भुगतान अभी चालू नहीं है। कृपया विद्यालय कार्यालय में जमा करें।", payOpening: "सुरक्षित भुगतान पृष्ठ खुल रहा है…",
  payChecking: "आपके भुगतान की पुष्टि हो रही है…", paySuccess: "भुगतान प्राप्त हुआ", payFailed: "भुगतान नहीं हो सका", payPendingNote: "बैंक से अभी पुष्टि नहीं मिली है। आमतौर पर कुछ मिनटों में हो जाता है — ताज़ा करने के लिए नीचे खींचें। आपसे दो बार पैसा नहीं कटेगा।",
  payReview: "ये शुल्क पहले ही जमा था, इसलिए अतिरिक्त राशि के बारे में विद्यालय आपसे संपर्क करेगा।", payDownload: "रसीद डाउनलोड करें", payAgain: "फिर से प्रयास करें", payRecent: "हाल के ऑनलाइन भुगतान",
  payLateNote: "आज तक का विलंब शुल्क शामिल है।", payStatus_Initiated: "पूरा नहीं हुआ", payStatus_Pending: "लंबित", payStatus_Success: "जमा", payStatus_Failed: "विफल", payStatus_Cancelled: "समाप्त",
  payStatus_Refunded: "वापस", payStatus_PartiallyRefunded: "आंशिक वापस", payReturning: "ऐप पर लौट रहे हैं…",
  receiptCancelled: "रद्द", refunded: "वापस", concessions: "छूट", myPayslips: "मेरी वेतन पर्चियाँ", noPayslips: "अभी कोई वेतन पर्ची नहीं।",
  netPay: "शुद्ध वेतन", gross: "कुल", deductions: "कटौती", superseded: "संशोधित पर्ची से बदली गई", notPaidYet: "अभी भुगतान नहीं",
  exams: "परीक्षाएँ", dateSheet: "परीक्षा कार्यक्रम", noUpcomingExams: "कोई परीक्षा निर्धारित नहीं।", results: "परिणाम", noResults: "अभी कोई परिणाम घोषित नहीं।", reportCard: "रिपोर्ट कार्ड",
  sessionResult: "अब तक का सत्र परिणाम", total: "योग", percentage: "प्रतिशत", grade: "ग्रेड", result: "परिणाम", pass: "उत्तीर्ण", needsImprovement: "सुधार आवश्यक",
  classRank: "कक्षा में स्थान", attendanceDays: "उपस्थिति", classTeacherRemarks: "कक्षा अध्यापक", principalRemarks: "प्रधानाचार्य", downloadPdf: "PDF डाउनलोड करें",
  absentShort: "अनुपस्थित", exempt: "छूट", classHighest: "कक्षा में सर्वाधिक", marksEntry: "अंक प्रविष्टि", marksToEnter: "अंक सूचियाँ लंबित (परीक्षा हो चुकी)",
  entered: "दर्ज", saveDraft: "ड्राफ़्ट सहेजें", submitForApproval: "स्वीकृति हेतु भेजें", returned: "लौटाया गया", status_Draft: "ड्राफ़्ट", status_Submitted: "स्वीकृति की प्रतीक्षा",
  status_Approved: "स्वीकृत", status_Published: "घोषित", nextExam: "अगली परीक्षा", latestResult: "नवीनतम परिणाम", noSheets: "अभी आपके लिए कोई अंक सूची नहीं।",
  theory: "सैद्धांतिक", practical: "प्रायोगिक", outOf: "में से", passMarks: "उत्तीर्णांक", remarks: "टिप्पणी",
};

export type Lang = "en" | "hi";
export type TKey = keyof typeof en;
const dicts: Record<Lang, Dict> = { en, hi };

type Ctx = { lang: Lang; t: (k: TKey) => string; setLang: (l: Lang) => void; locale: string };
const I18n = createContext<Ctx>({ lang: "en", t: (k) => en[k], setLang: () => {}, locale: "en-IN" });

export function I18nProvider({ children }: { children: ReactNode }) {
  const device = getLocales()[0]?.languageCode === "hi" ? "hi" : "en";
  const [lang, setLangState] = useState<Lang>(device);
  useEffect(() => {
    storage.get(KEYS.language).then((v) => { if (v === "en" || v === "hi") setLangState(v); });
  }, []);
  const setLang = (l: Lang) => { setLangState(l); void storage.set(KEYS.language, l); };
  return (
    <I18n.Provider value={{ lang, setLang, t: (k) => dicts[lang][k] ?? en[k], locale: lang === "hi" ? "hi-IN" : "en-IN" }}>
      {children}
    </I18n.Provider>
  );
}

export const useI18n = () => useContext(I18n);

/** Dates are shown in the user's language; API dates are ISO (yyyy-mm-dd or UTC timestamps). */
export function useFormat() {
  const { locale } = useI18n();
  const parse = (iso: string) => new Date(iso.length === 10 ? `${iso}T00:00:00` : iso);
  return {
    date: (iso?: string | null) => (iso ? parse(iso).toLocaleDateString(locale, { day: "numeric", month: "short", year: "numeric" }) : "—"),
    dayMonth: (iso: string) => parse(iso).toLocaleDateString(locale, { day: "numeric", month: "short" }),
    weekday: (iso: string) => parse(iso).toLocaleDateString(locale, { weekday: "short" }),
  };
}
