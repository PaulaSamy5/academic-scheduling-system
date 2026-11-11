# Timetable assistant (chat-based AI planner)

Status: redesigned and tested **locally**, 2026-11-11. Not committed, not deployed, nothing in Production. Rules: [REQUIREMENTS.md](REQUIREMENTS.md) §12d (R-PLN-01 … R-PLN-16).

## The whole workflow

**Select the term → Generate → Chat and adjust → Review → Apply.**

1. Open **AI Assistant** in the side menu. A welcome message (Egyptian Arabic by default, English with the language switch) says what the assistant does.
2. The term is the one already chosen at the top. Optionally pick the program(s) and level(s); by default everything. Press **جهّز الجدول المبدئي / Generate Initial Timetable**.
3. The first timetable appears next to a chat. It follows the college rules (below). Browse it by group or teacher, by program and level; each group's study days, its Saturday-or-Thursday holiday and Level 4's extra holiday are shown, and a teacher's free days too.
4. Ask for changes in the chat, in Egyptian Arabic or English. Or drag a session on the board.
5. **راجع وطبّق / Review & apply** lists exactly which sessions will be created or moved. The server checks the whole timetable again; you tick a confirmation and apply.

There are no settings screens: no weights, no constraint forms, nothing about the optimiser. The old configuration pages were removed, not hidden.

## The college rules (always on)

1. **Staff availability.** A teacher is scheduled only on available days. Confirmed days are never broken; provisional days produce a warning (and are preferred); "not set" behaves as before. Availability is never invented.
2. **Five study days per group.** Saturday **or** Thursday is the group's weekly holiday (never both as study days). The assistant picks the day more of the level's teachers cannot come on (confirmed availability counts fully, provisional half); a tie alternates by level, and *"Thursday off for as many groups as possible"* changes the tie-break. A group with enough sessions attends **every** one of its working days.
3. **Level 4 has one more free weekday** (default one of Sunday–Wednesday chosen the same way; Tuesday on a tie), the same for all Level 4 groups of a program. **Every kind of session counts**: a lab or section on a holiday is as much a breach as a lecture.
4. **No conflicts.** Every placement goes through the existing conflict engine (doctor, TA, group, room overlap, durations, audiences, eligibility, lecture-batch rules). A draft is only valid when the server's check finds none.

Business and Business Technology decide independently (their own holidays, their own Level 4 day); a request that names a program only changes that program.

## Talking to it

The parser is plain rules, no outside service. It understands (examples are real, from the tests and the browser run):

| You say | What happens |
|---|---|
| خلي دكتور سعد أجازته يوم الاتنين | the doctor has no session at all on Monday (a hard rule for the search) |
| عايز سنة رابعة تكون أجازتها يوم التلات / غير أجازة سنة رابعة ليوم الأربعاء | Level 4's extra holiday; a later request replaces the earlier one |
| حاول تفضّي يوم السبت للمعيدين | all TAs free on Saturday where possible; says who could not |
| قلل الفترات الفاضية بين المحاضرات | fewer empty periods; says "was 1, now 0" |
| خلي يوم الخميس أجازة لأكبر عدد من الجروبات | prefers Thursday as the holiday |
| خلي معامل المستوى التاني في أيام مختلفة | each group's labs on different days |
| متخليش أي جروب عنده محاضرات متأخرة كل يوم | nothing after period 5 where possible |
| وزع محاضرات الدكتور ده على يومين | "this doctor" = the one selected on the board, or it asks which |
| المجموعة دي عندها يوم طويل | improves the selected group's distribution |
| حاول تخلي المعيدين اللي شغالين مع بعض ينزلوا في نفس اليوم | ambiguous → one question: the TAs of the same course? (tap أيوه / لا) |
| الغي آخر طلب / ابدأ من الأول / أقول إيه؟ | undo, start over, help |

Arabic names typed in Arabic match the Latin names stored for people (أحمد ↔ Ahmed, رهام ↔ Reham, سعد ↔ Saad, سيد ↔ Sayed) by sound. Spelling variants of Arabic (أ/ا, ة/ه, ى/ي, digits) are normalised; the word for 3 is read as Tuesday only after "يوم" or with "ال".

**For every request** the assistant understands it, finds the affected sessions, changes the draft with as few moves as it can (first only those sessions, then the ones sharing a group or teacher, only at the end everything), re-checks every rule, shows what moved, and says honestly what it could not achieve. If something is unclear it asks **one short question** (a tap or a typed answer). A message it does not understand gets an answer with examples, never silence. A request that cannot be done is **refused with the reason**, the draft stays as it is, and it offers a nearby alternative that does work ("لكن ينفع «سنة رابعة: أجازتها الاتنين». أنفّذه؟").

## Draft safety

* Generating, chatting, dragging, saving a draft and regenerating never touch the official timetable (tested: the session count of the term stays 0).
* **Apply** shows the exact list, needs a ticked confirmation, and the server re-validates the whole draft first (the college day rules included): a draft with any breach, or naming a session not in the plan, is refused with nothing changed. Existing sessions keep their groups, teachers, type and length; only day, period and room change; nothing is deleted.
* Manual edits are checked immediately; a lab dragged onto a holiday is flagged as a conflict (R-PLN-13).

## Architecture (reused, not duplicated)

* Engine: `Domain/Planning` — the existing seeded greedy + local search over the existing `ConflictEngine`; new `DayPolicy` (holidays), new soft terms (attend working days, late sessions, spread, TAs of a course together, groups to improve, teacher day limits, role days off) in `PlanScorer`.
* Chat: `Domain/Planning/Chat` (`ChatParser`, `ArabicText`, `ChatConfig`) and `Api/Features/Planner/PlannerChatService` + `PlannerChatTexts` (Arabic and English words). `POST /api/terms/{id}/planner/chat`. The server keeps no conversation: each message carries the requests so far and the current draft.
* The older endpoints (validate, apply, drafts) are reused; they now also take the requests so the same rules are checked.
* UI: `frontend/src/pages/planner/` (`AgentPage`, `ChatPanel`, `Board`, `i18n`, `planner.css`), pure logic in `api/planner.ts`.
* Language: Egyptian Arabic (RTL) and English (LTR) with a switch; remembered; layout uses logical properties; numbers, times, course codes and names stay left-to-right; names of people, groups and courses are never translated.

## Tests (2026-11-11)

* Engine — `CollegeDayRulesTests` (14): five days with Saturday off; five days with Thursday off; never both; Level 4 four days and two free days, the same for its groups; every session type counts (lab, section, lecture on a holiday = conflict); confirmed availability with the day rules; a doctor's and a TA's requested day off; all TAs free on Saturday; an impossible request is a blocker; a level with few sessions is not forced onto invented days; Business and Business Technology independent; alternation and preferences; rules can be left out; the new soft requests. Plus the existing 22 engine tests.
* Chat parser — `ChatParserTests` (36): every sentence of the brief, ambiguity questions and answers, name matching (15 Arabic/Latin pairs, Saad vs Sayed), stale questions not hijacking new requests, English.
* API — `PlannerChatApiTests` (12): first draft rules, Arabic doctor/TA requests, Level 4 and program independence, questions and answers, refusal with alternative, English, undo/start over, apply needs confirmation and refuses breaches, the official timetable never changes during chat. Plus the existing planner API tests.
* UI logic — `planner.test.ts` (16): views, board cells, moving, hand edits, free days (every session type counts), apply summary, both languages have every word.
* End to end: the real API on a throwaway database with a Business Technology + Business world, driven in Edge in Arabic (RTL), English (LTR) and dark.

Totals: **437 domain, 99 API, 217 UI-logic** tests pass; `tsc` clean; production build succeeds.

## Screenshots (`docs/planner-screenshots/`)

`ar/` Arabic RTL, `en/` English LTR, `dark/` Arabic in dark theme; `transcript-ar.json` / `transcript-en.json` are the real conversations.

| File | Shows |
|---|---|
| `ar/01-welcome` · `en/01-welcome` | the welcome and the one primary action |
| `ar/03-first-draft` · `en/03-first-draft` | the generated draft and the chat |
| `ar/04-level4-group-week` | Level 4 group: study days, Thursday holiday, extra holiday |
| `ar/05-normal-group-week` | a normal group: five days, Saturday holiday |
| `ar/10` … `ar/16`, `ar/21`, `ar/22` | requests in Egyptian Arabic and the result |
| `ar/17`/`18`, `ar/19`/`20` | the two kinds of clarifying question |
| `ar/23`/`24` | a request that cannot be done, the alternative, accepted |
| `ar/25` | a message that is not understood |
| `ar/26-teacher-free-days` | a teacher's free days |
| `ar/30` … `ar/33` | selecting a card, dragging, the conflict, fixed again |
| `ar/34-review-before-apply` | exactly what will change before applying |
| `en/35-applied`, `en/36-official-timetable` | applied (real), and the official timetable afterwards (70 sessions) |

## How to try it yourself

1. Open the app (`http://localhost:5173`), sign in, open **AI Assistant**. The term is the one at the top left.
2. Press **جهّز الجدول المبدئي**. Look at a normal group (five days) and a Level 4 group (four days, two holidays).
3. Type, for example: `خلي دكتور X أجازته يوم الاتنين` (use a real doctor's name, in Arabic or Latin letters), `سنة رابعة أجازتها الأربعاء`, `قلل الفترات الفاضية`, `وزع محاضرات الدكتور ده على يومين` (select the doctor in the Teacher view first, or answer the question).
4. Drag a card onto another day, see the conflict, press **رجّعها**. Use **رجّع آخر تعديل** or the small × on a request.
5. **راجع وطبّق**, read the list, tick the confirmation, apply. Everything before this step leaves the official timetable alone.
6. Switch the language with **عربي | EN**; the whole page, including the direction, changes.

## Limits (honest)

* The understanding is rules, not a language model: it handles the phrasings in the tests and close variants; anything else gets the "I did not understand, try …" answer. Adding a phrasing is a small change in `ChatParser`.
* A name typed in Arabic is matched to the stored Latin name by sound; two names that sound the same trigger a question, and a very short name (one consonant) cannot be matched from Arabic.
* "Staff free days" for the whole teaching staff are visible per teacher (Teacher view); there is no separate staff dashboard on purpose.
* The college rules are fixed in the engine for this version (five days, Saturday-or-Thursday, Level 4 extra day); a request can move them (a group's holiday, the Level 4 day, an extra day for another level) but not remove them.
* End-to-end data was a synthetic Business Technology + Business world on the throwaway test database, not the local development database (reaching it needs a sign-in the assistant does not have).
* A request that touches many sessions (for example "TAs of a course on the same days") can move a lot of them; the chat says how many.
* The draft is shown on its own board (the existing Timetable grid is tied to saved sessions); cards, drag and drop, conflict colours and themes are reproduced.
* The search is a heuristic: a good arrangement, not a proven optimum.
