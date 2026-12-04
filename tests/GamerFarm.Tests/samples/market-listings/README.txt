The rebuilt Community Market's own queries for an account's listings, buy orders and wallet (2026-12), as its page
script asks them: GET /market/actions?q=<name>&qp=<JSON array> with the header "x-valve-request-type: queryAction".

signed-out-*.json are Steam's real answers to a request with no session (HTTP 401), saved 2026-12-04.
The other files are signed-in answers shaped field for field after what the market page's script reads from them
(CTQlMLAb.js, Cgz1jbTQ.js, _tWsb7uD.js and DOKtOX0o.js on cdn.fastly.steamstatic.com/steamcommunity/public/ssr/,
2026-12-04): made-up ids, names and prices, no real account's data.

  QueryMyListings     qp [start, count, {"bGetAllData":true,"category":"active"|"onhold"|"pendingconfirmation"}]
                      data: eResult, bMore, cTotalListings, rgListings[{listing{listingid, time_created, price,
                      steam_fee, publisher_fee, currencyid, status, asset{amount}}, asset{appid, contextid, assetid},
                      description{appid, market_hash_name}, recent_price, recent_price_currency, market_low}]
  QueryMyBuyOrders    qp [start, count, true]
                      data: eResult, bMore, cTotalBuyOrders, rgBuyOrders[{order{buy_orderid, price, quantity,
                      quantity_remaining, wallet_currency}, description{appid, market_hash_name}}]
  QueryUserBillingInfo qp []
                      data: success, eResult, wallet_info, confirmation_type, require_billing_info, billing_address,
                      billing_states, tax_rate, ...
