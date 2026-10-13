# AuraBar ko VS Code + Claude Code se kaise banaye (Step-by-step, Hinglish)

## 1. Pehle ye install karo (Windows PC par)
1. **Visual Studio 2022 (17.10+)** — workload: ".NET desktop development" + "Windows application development"
   (WinUI 3 templates aur Windows App SDK tooling isi se aate hain). VS Code se bhi code karoge, par
   build tools ke liye ye zaroori hai.
2. **.NET SDK** (latest LTS) — `dotnet --version` se check karo.
3. **VS Code** + extensions: *C# Dev Kit*, *Claude Code*.
4. **Git** (optional par recommended — har phase ke baad commit karna).
5. **Gemini API key** — https://aistudio.google.com/apikey (app ke Settings me daalna, code me nahi).

## 2. Folder setup
```
AuraBar/
├─ CLAUDE.md                     ← Claude har session me ye khud padhta hai
├─ HOW-TO-USE-WITH-CLAUDE.md     ← ye file (aapke liye)
└─ docs/
   ├─ 01-PRODUCT-SPEC.md
   ├─ 02-ARCHITECTURE.md
   ├─ 03-DESIGN-SYSTEM.md
   ├─ 04-PERFORMANCE-BUDGET.md
   ├─ 05-BUILD-PHASES.md
   ├─ 06-TESTING-CHECKLIST.md
   ├─ inspiration/               ← hitodama.in ke screenshots yaha daal do (png)
   └─ features/F0 … F8 *.md
```
VS Code me **AuraBar folder open karo** (File → Open Folder), phir Claude Code panel kholo.
`git init` karke pehla commit kar lo.

> Tip: hitodama.in ke 3–5 screenshots `docs/inspiration/` me daal do — Claude un images ko dekh kar design better match karega.

## 3. Copy-paste prompts (ek-ek karke, har phase alag session/chat me)

**Prompt 0 — samjhao pehle**
```
Read CLAUDE.md and every file in docs/ (including docs/features). Don't write code yet.
Summarize your understanding of AuraBar in 10 bullets, list any open questions or risks,
and confirm the plan for Phase 0.
```

**Prompt 1 — Phase 0**
```
Implement Phase 0 from docs/05-BUILD-PHASES.md exactly. Follow CLAUDE.md rules.
When done: build, run tests, show me the file tree, and stop.
```

**Prompt 2..10 — har agla phase**
```
Implement Phase <N> from docs/05-BUILD-PHASES.md. Before coding, read the related
docs/features/*.md, 03-DESIGN-SYSTEM.md and 04-PERFORMANCE-BUDGET.md.
After coding: build, fix warnings, go through the Phase <N> items in 06-TESTING-CHECKLIST.md,
then give me a summary + exact steps to test it manually, and stop.
```

**Bug aaye to**
```
When I do <steps>, I expect <X> but get <Y>. Error/log: <paste>.
Find the root cause, fix it without breaking the performance rules, and explain the fix.
```

**Design improve karwana ho**
```
Look at docs/inspiration/*.png and the current <Tab> page. Make it closer to that feel
(spacing, glass, motion) using ONLY tokens from Themes/Tokens.xaml. Show before/after reasoning.
```

**Performance check**
```
Audit the code against docs/04-PERFORMANCE-BUDGET.md. List every timer, event subscription
and cache, whether it stops on hide, and fix any violation.
```

## 4. Achhi aadatein
- Ek session = ek phase. Lambi chat me Claude purani baatein bhool sakta hai; naya phase = naya chat.
- Har phase ke baad app khud chala ke test karo, phir `git commit`.
- Koi cheez change karni ho (jaise naya tab) → pehle `docs/` me spec update karo, phir Claude ko bolo.
- Gemini ka model ID naya aaye to sirf app ke Settings me badlo — code change ki zarurat nahi.
