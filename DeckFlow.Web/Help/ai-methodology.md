---
title: How DeckFlow Uses AI
summary: Which tools are pure math, which generate prompts you run yourself.
order: 90
---

# How DeckFlow Uses AI

DeckFlow is deterministic-first. This page states exactly where AI is and is not involved.

## No AI in analysis results

Commander Mana Base Analyzer, Commander Bracket Checker, Commander Categories, Cut Lab, Deck Modules, Moxfield–Archidekt Deck Sync, MTG Decklist Converter (Convert Deck), Card Lookup, and Mechanic Rules compute results without AI. Their results depend on your inputs, your settings, and the reference data available at the time.

## Prompt tools: you run the AI, not us

Deck Analysis, Deck Primer, Deck Comparison, cEDH Meta-Gap, Deck Version Tracker's evolution prompt, and Ask a Judge's backup generator produce prompt text for you to copy. Commander Mana Base Analyzer and Commander Bracket Checker also offer optional land-swap and fair-swap prompts, respectively. DeckFlow never sends your deck to an AI service on your behalf, and never publishes AI output as site content. What you paste, where you paste it, and what you do with the answer is entirely yours.

If Deck Primer or Deck Comparison flags a restored prompt as using an outdated or unknown Commander ruleset, regenerate it before copying.

## Category knowledge

Category Suggestions can use a reference deck, the bundled Scryfall oracle-tag index, or cached category data. It classifies cards without an AI model.
