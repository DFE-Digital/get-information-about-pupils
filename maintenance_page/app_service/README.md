# App Service maintenance page

The legacy App Service runs on Windows behind the ASP.NET Core Module. When a file named
`app_offline.htm` is in the site root (`site/wwwroot`), the module stops the app and returns
that file with a `503` for every request. Delete the file and the app starts on the next
request.

Every request gets the page, including requests for stylesheets and images, so
`app_offline.htm` must stay self-contained. Keep its CSS and SVGs inline.

## App Gateway health probe

While the page is up, every request gets a `503`, including the App Gateway's health probe.
The probe only counts `200-399` as healthy by default, so the gateway marks the backend as
down and returns its own `502` instead of the page. Before enabling, let the probe accept
`503`:

```sh
az network application-gateway probe update -g <rg> --gateway-name <agw> -n <probe> \
  --match-status-codes 200-399 503
```

If the probe also has a body match, clear it, or the maintenance page fails it.

After disabling, put the probe back. While `503` counts as healthy, the gateway can't detect
a real outage:

```sh
az network application-gateway probe update -g <rg> --gateway-name <agw> -n <probe> \
  --match-status-codes 200-399
```

## Enable

Update the App Gateway probe first (see above).

```sh
az login
az webapp deploy --resource-group <rg> --name <app> \
  --src-path maintenance_page/app_service/app_offline.htm \
  --type static --target-path app_offline.htm
```

## Disable

```sh
az rest --method delete \
  --url "https://<app>.scm.azurewebsites.net/api/vfs/site/wwwroot/app_offline.htm" \
  --headers "If-Match=*" \
  --resource "https://management.azure.com/"
```

Or in the portal: App Service, then Advanced Tools (Kudu), then Debug console. Delete
`site/wwwroot/app_offline.htm`.

Then restore the App Gateway probe (see above).

A deployment of the app while the page is up may delete `app_offline.htm` and bring the app
back. Check the site after any deploy.
