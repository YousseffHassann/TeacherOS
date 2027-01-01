# Muthabr — Teacher & Center Admin Manual

Welcome to Muthabr — your complete workspace for running private lessons or a small
education center. This guide walks through everything in the order you'll actually use
it: set up your classes, add students, then run the day-to-day (lessons, attendance,
homework, exams, payments) with the AI assistant helping along the way.

> **العربية:** يدعم النظام اللغة العربية بالكامل. اضغط على زر **ع / EN** في الشريط
> الجانبي (أو في صفحة تسجيل الدخول) وسيتحول كل شيء فورًا إلى العربية مع اتجاه من
> اليمين إلى اليسار. اختيارك محفوظ دائمًا.

---

## 1. Getting started

1. Open the app in your browser and sign in with the email and password you received.
2. You land on the **Dashboard** — your daily overview: student count, today's
   sessions, overdue payments, and missing homework.
3. Use the sidebar to navigate. The **bell icon** shows your notifications; the
   **ع / EN** button switches between Arabic and English instantly.

**A yellow banner about your subscription?** Your center's monthly Muthabr
subscription ends within 14 days — renew it from the **Subscription** page (pay online,
or pay your provider and they record it). After the paid period there is a short grace
window; once that passes the system stops serving requests until you renew.

---

## 2. Set up your teaching structure (one-time)

Do this once, in this order:

1. **Subjects** — the things you teach (e.g. "Mathematics", "Physics").
2. **Courses** — a subject at a level for a term (e.g. "Math — Grade 10 — Term 1"),
   with optional start/end dates and description.
3. **Groups** — the actual class sections inside a course (e.g. "Sat/Tue 4 PM"), each
   with a **capacity** and a weekly schedule. Students are enrolled into groups.

---

## 3. Students & parents

### Adding students

**Students → Add Student.** Name is required; add phone, guardian info, school year and
notes as useful. Everything on one student lives on their profile page: parents, portal
account, QR pass, payment status, and attendance summary.

### Linking parents

From the student's page, link an existing parent or create a new one, choosing the
relationship (father/mother/guardian). One parent can be linked to several children —
they'll see all of them in their Family portal.

### The monthly QR pass

Every student has a personal QR code, **valid for one calendar month** and renewed
automatically — open the student's page and the current month's code is always there.

- **Print or share it**: use the QR image as the student's monthly entry pass.
- **Scan it** at the door (see Attendance below) to mark the student present in one motion.
- **Lost or leaked?** Press **Regenerate** — the old code stops working immediately.
- Codes contain no personal data — just an opaque token that only your system can resolve.

#### Print every student's card at once

Open **Students → Print QR cards**. One page shows a ready-to-print card for every
active center student (online-only students have no entry pass, so they are skipped),
and any student who doesn't have this month's code yet gets one on the spot.

- **Your logo on every card**: press **Upload logo** right on that page (or in
  **Account settings → Center branding**). PNG, JPG or WebP up to 2 MB. The logo is
  printed next to your center's name at the top of each card, with the Muthabr mark in
  the footer. Change or remove it any time — the cards update immediately.
- **One group only**: pick a group in the **Group** filter to print just its members.
- Press **Print all cards** — cards come out 8 per A4 page, ID-card sized, in both
  Arabic and English. Cut along the borders.
- Reprint at the start of each month: the sheet always shows the current month's codes.

- **Portal identity**: in **Account settings → Portal identity** pick your accent colour (or
  press **Pick from logo**) and write a short tagline in both languages. Students and parents
  then see your logo, name and colour on every page of their portal — the app wears your
  brand.

### Portal accounts

Give students and parents their own logins:

- On a **student's** page: **Create portal account** (email + password). They log into
  the **Student Portal** to watch lessons, submit homework, take exams and see grades.
- On a **parent's** page: same button. They log into the **Family Portal** to follow
  each child's attendance, homework and grades — and they automatically receive
  **absence alerts** and payment reminders.

---

## 4. Enrollment

Open a group → **Enroll students** → pick one or many. The system enforces the group's
capacity and never duplicates an enrollment. Dropping a student keeps their history;
re-enrolling reactivates them. A student can be in several groups (different subjects).

### 🎡 Wheel of Fate (random student picker)

Open a group → **Spin the wheel** (also the 🎡 icon in the groups list). Every active
student in the group becomes a slice; press **Spin** (or the space bar) and the wheel
ratchets past the names, lands with a fanfare and confetti, and shows who answers next —
with a verdict line nobody can argue with. Useful for picking who goes to the board,
who reads next, or who gets the bonus question.

- **No repeats** (on by default) drops each picked student from the wheel until everyone
  has had a turn; **Reset** starts a new round. Tap any name under the wheel to skip an
  absent student or bring one back.
- **Only today’s attendees** appears once you have taken attendance for the group today
  and limits the wheel to students marked Present or Late.
- **Projector mode** puts the wheel full-screen for the class display; **Sound** and
  **Say the name** (browser voice) can be switched off.

Picked names and the switches are remembered per group on that device, so a round
survives a page refresh.

### 🏟️ Arena (live quiz games)

**Arena** in the sidebar turns any topic into a live game show: you host on the projector,
students answer on their phones against the clock, and every game feeds their XP league.

1. **New game** → title, course, group (or all groups of the course) and seconds per
   question → **Create & add questions**.
2. Add questions from any mix of sources: **Generate with AI** (topic, count, difficulty,
   Arabic or English — edit anything afterwards), **From an exam** (multiple-choice and
   true/false questions are copied), **From the question bank** (tick approved questions),
   or type **Multiple choice** / **True / False** questions by hand. Click a shape to mark
   the correct option; per-question seconds and points are optional.
3. **Open lobby** → the host screen shows a six-digit **code**. Students open Arena in their
   portal and either tap the game (it appears for their group automatically) or type the
   code. Names pop onto the screen as they join.
4. **Start** (or the space bar): each question runs a countdown; the answer tally counts
   up; the reveal happens automatically when time is up or everyone has answered (or press
   **Reveal now**). The reveal shows the answer split, the correct option, your explanation
   and the top five — then **Next question**, and **Show podium** after the last one.
5. The podium awards **XP** (played, correct answers, podium/champion, perfect run, hot
   streak, fastest answer) and sends every parent a message with their child's placing.

Points reward speed — a correct answer is worth full points instantly, sliding to half at
the deadline, plus a bonus for consecutive correct answers. Late answers are refused, and
students never see whether they were right until the reveal. **Results** breaks the game
down question by question (class accuracy, the hardest question, fastest answer), and the
**XP league** at the bottom of the Arena page ranks any group by total XP.

---

## 5. Lessons & protected content

**Lessons → New lesson.** Choose the course, optionally a specific group (or leave it
course-wide), give it a title/description, and set it **Published** when it's ready —
students only ever see published lessons of groups they're enrolled in.

Attach materials to any lesson:

- **Upload files** — videos (mp4/webm), PDFs, documents, slides, images (up to 3 GB, subject to hosting storage and request limits).
  During upload, a progress bar shows the percentage and bytes sent. At 100%, wait
  for the saved confirmation before closing the page. You can cancel an upload.
  Errors explain the cause and next steps; after a connection failure or timeout,
  check the resources list before selecting the file again to avoid duplicates.
- **External links** — YouTube/Vimeo/Drive links open in the portal.

**Your content is protected.** Uploaded files are never publicly reachable: playback
happens inside a protected player through short-lived access passes tied to each
viewer, with **the viewer's own email floating over the video as a watermark**. There
is no download button, no shareable file URL, and right-click/picture-in-picture are
blocked. If a recording of your video ever circulates, the watermark identifies whose
account it came from.

---

### Lesson posters (cover images)

Open a lesson and use the **Poster** card at the top: drop an image or press **Upload
poster** (PNG, JPG or WebP; big photos are shrunk in your browser before upload). Students
see the poster on the lesson card, on the home page's "continue learning" card and as the
banner of the lesson page. No poster? They see a generated cover in your center colours with
the lesson's initials — every lesson looks finished either way.

### Live lessons

Open a **published** lesson and use the **Live lesson** card. Pressing **Go live** notifies
the lesson's students (and their parents); they watch inside the lesson page, and the home
page shows them a **Live now** strip. On WhatsApp and Telegram the notification includes the
link to the lesson, so a tap opens it (after signing in, if they are not already).

- **YouTube link** — start an *unlisted* live stream on your own YouTube channel (YouTube
  Studio → Go live), then paste its link and press **Go live**. Free. Remember that anyone
  who gets the link can also watch it on YouTube.
- **Protected stream** — offered only if the platform enabled it for your center. Press
  **Go live**, then copy the **Server** and **Stream key** shown into OBS (Settings → Stream →
  Custom) or a phone streaming app, and start streaming. The card says *Your broadcast is
  arriving* once it does. Only your students can watch. The two values stay the same for your
  next lessons — keep the key to yourself.

While you are live the card shows how many students are watching, and **Preview what students
see** plays the stream as they get it. Press **End live lesson** when you finish:

- **The recording is saved to the lesson's materials** — at once for YouTube (the same link),
  a minute or so later for a protected stream, where it becomes a protected video with the
  watermark, view limits and watch report like any upload.
- **Students who followed the lesson are marked present** on their group's attendance sheet
  (shown as *Online*), which also counts the lesson's videos as watched for them. Following
  means about half the session with the page open; opening it for a moment does not count.
- A student whose fees have lapsed cannot join — the same rule as the QR pass at the door.

## 6. Attendance

Two ways to take it — use whichever fits the moment:

**A. Roster grid** — **Attendance → New session** (pick group, date, time), then tap
each student: Present / Absent / Late / Excused. Add a note where needed. You can
correct any mark later; totals update instantly.

**B. QR scan at the door** — open **QR Check-in**, point the camera (or a USB scanner)
at each student's monthly pass. The system identifies the student and, if you've linked
an open session, marks them **Present** immediately. Expired (last month's) or revoked
codes are rejected on the spot.

**Automatic absence alerts:** the moment you mark a student Absent, their linked
parents get a notification — no extra step. (Changing an existing Absent mark doesn't
re-send.)

---

## 7. Assignments (homework)

**Assignments → New**: pick the group, set instructions, due date and max score, then
**Publish**. Students submit text answers from their portal; late submissions are
flagged automatically, and students may revise their answer until you grade it.

**Grading:** open the assignment → the roster shows every enrolled student —
**including those who haven't submitted**. Enter score + feedback per submission.
Students can write with the symbol keyboard and attach **photos** of work done on
paper (or a drawing); the photos sit under the answer — click one to open it full size.

**Chasing homework:** press **Send reminder** — only students who haven't submitted
get notified.

---

## 8. Exams

**Exams → New** opens the builder:

1. Set title, group, availability window (from/to) and duration in minutes.
2. Add questions: **multiple choice** (mark the correct option), **true/false**,
   **short answer** (expected answer), or **essay**. Points per question.
   An essay can carry a **model answer** (the key points a full-mark answer must
   contain). Students never see it — it is your marking guide, and it turns on
   **AI grading** for that essay. Leave it empty to grade the essay yourself.
3. **Publish** when ready. Students can start once, inside the window; a live
   countdown runs and the exam **auto-submits at the deadline**.

> Once any student has started, questions are **frozen** — you can no longer edit them
> (fairness). The one exception is the essay **model answer**, which stays editable on
> the edit page so you can add it later and still have the submitted essays graded.

**Grading & results:** objective questions are **graded automatically** the moment a
student submits. Essays with a model answer are **graded by the AI** right after the
submission: the score counts towards the total immediately, but the answer shows as
**"AI graded · review"** together with the AI's feedback until you look at it. Open
**Results** to see scores, per-question statistics (which questions everyone missed),
and to review or grade essays — totals recompute as you go:

- **Confirm** an AI score as-is or type your own points and comment, then save. Saving
  is the review: the "review" flag clears and the AI will never change that score again.
- **✨ Grade essays with AI** scores every pending essay across all submitted attempts
  (for example after you added a model answer to an exam already taken). Tick *re-grade
  earlier AI scores* if you improved the model answer; your own scores are never touched.
- Essays without a model answer stay **pending** for manual grading, as before.
- Students may answer short-answer, essay and drawing questions with **photos** of
  their written working. A photographed answer always waits for you: the AI does not
  read photos, and a short answer whose typed text does not match is held for your
  review instead of being marked wrong.

**Grades** combines assignments + exams into a per-student summary.

---

## 9. Payments

1. **Create payment plans** — name + amount + cycle (monthly / quarterly / one-time).
   You can delete an unassigned plan from the plans list after confirming. Plans
   assigned to any student cannot be deleted, including plans with paused or ended
   subscriptions, so balances and payment history stay available.
2. **Subscribe students** to a plan from their profile (start date matters — dues are
   counted from it).
3. **Record payments** as money comes in (amount, date, method, note).
4. **Accept online payments** (optional): under **Online payments**, connect your center's own
   Paymob or Kashier account. Families can then pay by card or mobile wallet, or — with
   Kashier — in cash at a Basata kiosk using a code. Paid amounts are recorded for you.

The system computes who owes what **live**: expected = elapsed periods × plan amount,
minus what's been recorded — so status (Paid / Partial / Unpaid) is never stale. The
**Overdue** list shows every family behind, and **Send reminders** notifies all of them
(and their parents) in one click.

---

## 10. Announcements & notifications

**Notifications → Announce**: write a title + message and send to one group or to
everyone in your center. Recipients see it on their bell (students and parents too, in
their portals). Your own bell collects everything addressed to you; unread counts clear
as you read.

Automatic notifications you never have to send manually: absence alerts to parents,
payment reminders (from the Payments page), homework reminders (from an assignment).

**On phones.** Families can add Muthabr to their home screen — no app store — and turn on
notifications there; from then on everything above also lands on their lock screen, even
with Muthabr closed — and so do your replies in **Messages**, while their messages reach
your phone the same way. The Muthabr icon shows how many things are still unread, like any
messenger's. You don't send anything differently. The steps are in the parent and
student manuals (in short: install from the **Notifications** page on Android, or Safari's
**Share → Add to Home Screen** on iPhone, then tap **Turn on notifications**). Do the same
on your own phone from **Notifications** or **Account**. Two things to tell parents: on an
iPhone it only works from the home-screen icon, and a linked Telegram or WhatsApp is still
the surest channel on phones that block background apps.

---

## 11. Reports

**Reports** gives you a per-group health check: **attendance rate**, **homework
completion rate**, and **exam average** — computed over your real data. Use it to spot
a group drifting before it becomes a problem.

---

## 12. AI Tools ✨

Your AI assistant drafts, you decide. Five tools, each producing an **editable draft** —
nothing is sent or published automatically. Output follows your chosen language
(Arabic or English).

| Tool | What it does |
|---|---|
| **Exam generator** | Describe topic, level and question mix → a complete draft exam appears in the exam builder for you to edit and publish. |
| **Homework generator** | Topic + level → a draft assignment ready to review. |
| **Lesson summary** | Paste your lesson notes → a clean student-facing summary. |
| **Parent message** | Pick a student → a polite progress message drafted from their *actual* attendance, grades and payment status. |
| **Student insights** | Pick a student → strengths, risks and suggested actions based on their real data. |

Generation history is kept so you can reuse past drafts. (Fair-use limit: 10
generations per minute.)

---

## 13. Assistant accounts

Share the daily work without sharing your password. Under **Assistants** in the sidebar
you can create a login for a secretary or co-worker:

1. Enter their name (English and Arabic), email, phone and a **temporary password**.
2. Give them the email and password. On their first sign-in they must choose their own
   password before doing anything else.

An assistant works exactly like you — students, parents, groups, lessons, attendance,
QR check-in, recording payments, announcements, messages, the AI assistant — with two
exceptions: the **revenue** tiles and charts on the dashboard are not shown to them, and
they cannot open the Assistants page or create other assistants.

From the same page you can **edit** their name and phone, **reset** their password (they
are signed out everywhere and must change it again), **deactivate** them temporarily
(they can no longer sign in until you reactivate them), or **remove** the account.

---

## 14. Tips & troubleshooting

- **A student can't see a lesson** → check the lesson is **Published** and the student
  is **actively enrolled** in that group.
- **A QR scan is rejected** → the pass is last month's (open the student page — the
  current one is there) or was regenerated. Reprint the current code.
- **"Too many attempts" at login** → wait one minute; login is rate-limited to block
  password-guessing.
- **Video stopped asking for access mid-lesson?** It won't — viewing passes renew
  automatically while watching, keeping your place.
- **Wrong language?** The **ع / EN** toggle is in the sidebar and on the login page.
- **You were logged out** → sessions refresh silently for up to 14 days of activity;
  after long inactivity just sign in again.

### Roles at a glance

| Role | Sees |
|---|---|
| **Teacher / Center Admin** | Everything in this manual, scoped to your center |
| **Assistant** | Everything a teacher sees, except the revenue figures on the dashboard and the Assistants page |
| **Student** | Student Portal: published lessons, homework, exams, grades |
| **Parent** | Family Portal: each linked child's attendance, homework, grades + alerts |

Your center's data is completely isolated — no other center's staff, students or
parents can ever see it.
