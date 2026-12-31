# 0014 – Counters on the source of a spell trigger

## Decision

Extend `castSpell` with an optional caster selector and an `addSourceCounters` action. Reuse the existing spell filter, counter helpers and draw executor. Keep the source permanent with each pending trigger so a second copy of the same card can resolve its own ability. The event fires at cast time regardless of whether the spell later resolves. A copied spell only triggers the separate cast-or-copy event.

| Source | Caster | Filter | Ordered actions | Other behavior |
| --- | --- | --- | --- | --- |
| Lieutenant Commander Data | Any player | Noncreature | Put one +1/+1 counter on Data | Spending counters to draw stays native |
| Uthros Research Craft | You | Artifact | Draw one, then add one charge to the ship | Read Station eligibility from the printed tier. Its power bonus remains a separate continuous rule |
| Ral, Crackling Wit | You | Noncreature | Add one loyalty to Ral | Loyalty activations and emblems stay native |

## Binding and execution

A missing controller means `you`, preserving older definitions. `opponent` depends on actual table casts. `any` includes the controller. `noncreature` is a spell-only filter and tests the cast card. Reject contradictory type filters, unsupported counter kinds, invalid counts and incompatible sources. Keep the supported counter vocabulary limited to power on creatures, charge on artifacts and loyalty on planeswalkers.

Match a unique front-face Oracle line. A Station prefix establishes an eligibility threshold. Recognizing the prefix alone leaves the ability body available to a matching cast rule. Generic effects, recognized body spans, saved readings and existing activation owners continue to prevent double counting. Sparse simulator fixtures use only bundled rules and recover the threshold from the inline tier. Disabling a definition must remove its cast benefit in both forms.

Snapshot eligibility at the cast. Resolve triggers that grow their own power before strongest-creature selection. When native counter triggers such as Ichormoon Gauntlet are present, standalone loyalty additions resolve alongside them in battlefield order. Preserve action order inside each rule. A removed source cannot receive counters. An independent draw can still resolve while its controller remains active. Counter handlers retain their existing notification and multiplier behavior.

## Acceptance

Exercise real printed lines and unfamiliar local cards. Check replay parity against the four-deck baseline, including the previously observed noncreature and artifact casts. Check the cost of the extra matching in the seeded benchmark. Investigate outcome changes before accepting them. Adding another card within these constraints should require only a JSON definition and tests.
