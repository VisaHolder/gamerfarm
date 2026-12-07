The rebuilt Community Market's own query for an account's market history (2026-12), as gamer.farm 2.1.4 asks it:
GET /market/actions?q=QueryMyHistory&qp=[start,count] with the header "x-valve-request-type: queryAction".

signed-out-history.json is Steam's real answer to a request with no session (HTTP 401), saved 2026-12-07.
Steam's own check on qp, signed out: [0,10] and [0,100] are taken; [0], [0,10,null], [0,10,{}], [0,10,true] and
["0","10"] get a 400 - so the query takes start and count and nothing else.

real/ holds real signed-in answers saved by 'market raw <account> history|listings' on the robot accounts old and
kylro (2026-12-07), masked by it (no SteamID64 in them). Each file is what 'market raw' writes: the query, the HTTP
status and the masked answer under "answer".

What the real history shows:
  data: eResult, bMore, rgEvents - 50 events a page, newest first
  each event: listing{listingid, asset{appid, contextid, id, classid, instanceid, amount, status, original_amount,
              unowned_id, unowned_contextid}, enhanced_appearances}, description{the item, market_hash_name ..},
              purchase, event_type, time_event, time_listing (both times in milliseconds)
  event_type 3 - sold:   purchase{received_amount, received_currencyid} (what the seller got)
  event_type 4 - bought: purchase{paid_amount, paid_fee, currencyid, added_tax}
  No listed (1) or taken-down (2) events at all (old: 33 sold, 17 bought; kylro: 34 sold, 16 bought).
  unowned_id is sometimes not the same as id.
