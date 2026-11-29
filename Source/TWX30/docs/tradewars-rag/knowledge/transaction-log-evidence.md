# TradeWars transaction evidence

- Use dated game logs for questions about something that happened. The saved XDB records observed game state and cannot establish a day's completed sales or a script run's earnings.
- Planet Merchant (`merch`, sometimes logged as Planet Merchant) uses the planetary trade negotiation flow. Start markers include `<Negotiate Planetary TradeAgreement>` and `Negotiate agreement with which planet`. Sector moves and a script completion message do not report sales.
- A sale prompt reads `How many units of … do you want to sell`. A response of zero skips the commodity. `Agreed, … units` confirms quantity only. Opening or final offers are negotiation, not receipts.
- A successful planetary sale can end with `You drive a hard bargain, but we'll take them.`, `You are a rogue! We'll take them anyway.`, or another acceptance variant. Confirm it from the next `You have … credits.` balance increasing from the balance immediately before that commodity's negotiation. Initial offers and counteroffers must not be counted as proceeds.
- Count successful commodity sales and distinct port sectors separately. One port visit may complete multiple sales. The `Command [TL=…]:[sector]` prompts identify the recorded sector; unknown sectors must remain unknown.
- SDT/TSDT starts, restarts after busts, and radio `Net … credits in … turns` summaries identify separate segments. Do not add gross sale lines to the corresponding net summary. If the question's run boundary cannot be determined, show what is verifiable or ask for the start.
- Search direct server wording and script aliases, not only terms used by the user. A returned excerpt limit is not an event count. For an aggregate, use a local parser or enough complete evidence to verify the result.
