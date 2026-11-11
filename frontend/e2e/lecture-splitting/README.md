# Lecture Splitting — UI scenario suite (opt-in, local only)

Drives the real UI (Playwright, using the installed Edge) through the Lecture Splitting scenarios, in light and dark themes and at tablet / phone width, and saves screenshots. It writes only to an **isolated copy** of your local development database.

```bash
# 1. build the frontend once (the review API serves it from backend/src/CourseScheduling.Api/wwwroot)
cd frontend && npm run build
# 2. create the review copy and start a second API on :5189 (your own API and database are untouched)
bash e2e/lecture-splitting/review-env.sh
# 3. run the scenarios
cd e2e/lecture-splitting && npm i && SHOTS=/path/for/screenshots npm test      # "node all.mjs 1,2" runs stages 1 and 2 only
```

Re-run `review-env.sh` before each run: the stages build on each other and change the review database. It needs the dev connection-string user-secret to point at `localhost` and refuses otherwise. Never point it at a shared or production database.

Stages: **1** create / reopen / cards / schedule / additional weekly slot · **2** adjust actual groups, edit with impact preview and confirmation, stale confirmation, removal decisions · **3** imported-session linking, Needs Attention, Business vs BT, courses without a plan, themes, tablet and phone.
