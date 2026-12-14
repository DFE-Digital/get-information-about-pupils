# App Service maintenance page

The legacy App Service runs on Windows behind the ASP.NET Core Module. When a file named
`app_offline.htm` is in the site root (`site/wwwroot`), the module stops the app and returns
that file with a `503` for every request. Delete the file and the app starts on the next
request.

Every request gets the page, including requests for stylesheets and images, so
`app_offline.htm` must stay self-contained. Keep its CSS and SVGs inline.

## Enable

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

A deployment of the app while the page is up may delete `app_offline.htm` and bring the app
back. Check the site after any deploy.
