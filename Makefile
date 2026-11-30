# Top-level Makefile for 5coy-archive.
# Currently focused on the `web` Blazor WebAssembly SPA.

DOTNET        ?= dotnet
CONFIGURATION ?= Debug

WEB_PROJECT      := web/web.csproj
WEB_TEST_PROJECT := web.test/web.test.csproj

.DEFAULT_GOAL := help

.PHONY: help clean build test run-local media-local photos photos-upload

help: ## Show available targets
	@grep -E '^[a-zA-Z_-]+:.*?## ' $(MAKEFILE_LIST) | \
		awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[36m%-12s\033[0m %s\n", $$1, $$2}'

clean: ## Remove build output for the web app and its tests
	$(DOTNET) clean $(WEB_PROJECT) -c $(CONFIGURATION)
	$(DOTNET) clean $(WEB_TEST_PROJECT) -c $(CONFIGURATION)
	$(DOTNET) clean $(MEDIA_SERVER)/local-media-server.csproj -c $(CONFIGURATION)

build: ## Restore and build the web app
	$(DOTNET) build $(WEB_PROJECT) -c $(CONFIGURATION)

test: ## Run the web unit tests
	$(DOTNET) test $(WEB_TEST_PROJECT) -c $(CONFIGURATION)

# ---- local development ---------------------------------------------------------------------
# `make run-local` serves media (PDFs, photos) from the local mirror of s3://5coy-cmc/media via
# local-dev/local-media-server; `make run-local MEDIA=live` uses the live media server instead.
# Either way it writes web/wwwroot/appsettings.Development.json (gitignored) with Media:BaseUrl.

MEDIA          ?= local
MEDIA_ROOT     ?= ../5coy-media
MEDIA_PORT     ?= 8090
LIVE_MEDIA_URL ?= https://www.5coy-cmc.org.uk/
MEDIA_SERVER   := local-dev/local-media-server
DEV_SETTINGS   := web/wwwroot/appsettings.Development.json

define write_dev_settings
	@printf '{\n    "Media:BaseUrl": "%s"\n}\n' "$(1)" > $(DEV_SETTINGS)
	@echo "Media:BaseUrl = $(1)"
endef

run-local: ## Run the site with hot reload, media from $(MEDIA_ROOT) on :$(MEDIA_PORT) (MEDIA=live for the live media server)
ifeq ($(MEDIA),live)
	$(call write_dev_settings,$(LIVE_MEDIA_URL))
	$(DOTNET) watch run --project $(WEB_PROJECT) --launch-profile web
else ifeq ($(MEDIA),local)
	@test -d "$(MEDIA_ROOT)" || (echo "No media mirror at $(MEDIA_ROOT): set MEDIA_ROOT=<path>, or use MEDIA=live" && false)
	$(call write_dev_settings,http://localhost:$(MEDIA_PORT)/)
	$(DOTNET) build $(MEDIA_SERVER)/local-media-server.csproj -c $(CONFIGURATION) -nologo -v q
	@# Run the built dll directly (not `dotnet run`) so there's one process to stop when the site stops.
	@$(DOTNET) $(MEDIA_SERVER)/bin/$(CONFIGURATION)/net10.0/local-media-server.dll \
	    --urls=http://localhost:$(MEDIA_PORT) --MediaRoot="$(abspath $(MEDIA_ROOT))" --PhotosRoot="$(abspath $(PHOTOS_BUILD))" & \
	  media_pid=$$!; \
	  trap 'kill $$media_pid 2>/dev/null' EXIT INT TERM; \
	  $(DOTNET) watch run --project $(WEB_PROJECT) --launch-profile web
else
	@echo "MEDIA must be 'local' or 'live' (got '$(MEDIA)')" && false
endif

media-local: ## Run just the local media server on :$(MEDIA_PORT)
	$(DOTNET) run --project $(MEDIA_SERVER)/local-media-server.csproj --no-launch-profile -- \
	    --urls=http://localhost:$(MEDIA_PORT) --MediaRoot="$(abspath $(MEDIA_ROOT))" --PhotosRoot="$(abspath $(PHOTOS_BUILD))"

# ---- photos -------------------------------------------------------------------------------

PHOTOS_SRC   ?= .photos-incoming
PHOTOS_BUILD ?= .photos-build
PHOTOS_ARGS  ?=
MEDIA_S3_URI ?= s3://5coy-cmc/media/photos

photos: ## Build photo renditions from $(PHOTOS_SRC) and add catalog stubs (PHOTOS_ARGS="--photographer REF --source ...")
	python3 .claude/skills/add-photos/scripts/prepare_photos.py $(PHOTOS_SRC) web/wwwroot --out $(PHOTOS_BUILD) $(PHOTOS_ARGS)

photos-upload: ## Upload built photos to S3 ($(MEDIA_S3_URI))
	aws s3 sync $(PHOTOS_BUILD) $(MEDIA_S3_URI) --cache-control "public, max-age=31536000"
