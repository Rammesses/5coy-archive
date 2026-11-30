# Top-level Makefile for 5coy-archive.
# Currently focused on the `web` Blazor WebAssembly SPA.

DOTNET        ?= dotnet
CONFIGURATION ?= Debug

WEB_PROJECT      := web/web.csproj
WEB_TEST_PROJECT := web.test/web.test.csproj

.DEFAULT_GOAL := help

.PHONY: help clean build test run-local media-local photos photos-upload photos-upload-dry-run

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
	    --urls=http://localhost:$(MEDIA_PORT) --MediaRoot="$(abspath $(MEDIA_ROOT))" & \
	  media_pid=$$!; \
	  trap 'kill $$media_pid 2>/dev/null' EXIT INT TERM; \
	  $(DOTNET) watch run --project $(WEB_PROJECT) --launch-profile web
else
	@echo "MEDIA must be 'local' or 'live' (got '$(MEDIA)')" && false
endif

media-local: ## Run just the local media server on :$(MEDIA_PORT)
	$(DOTNET) run --project $(MEDIA_SERVER)/local-media-server.csproj --no-launch-profile -- \
	    --urls=http://localhost:$(MEDIA_PORT) --MediaRoot="$(abspath $(MEDIA_ROOT))"

# ---- photos -------------------------------------------------------------------------------
# New photos go in $(PHOTOS_INGEST)/<album>/<photographer-ref>/. `make photos` writes their
# renditions to $(PHOTOS_DIR)/<album>/{original,web,thumb}/ (the local mirror of media/Photos in the
# bucket), adds catalog entries, and empties the ingest folder of everything it processed.

PHOTOS_DIR    ?= $(MEDIA_ROOT)/Photos
PHOTOS_INGEST ?= $(PHOTOS_DIR)/ingest
PHOTOS_ARGS   ?=
MEDIA_S3_URI  ?= s3://5coy-cmc/media/Photos

photos: ## Ingest new photos from $(PHOTOS_INGEST) into $(PHOTOS_DIR) (PHOTOS_ARGS='--source ... --taken ...')
	@mkdir -p "$(PHOTOS_INGEST)"
	python3 .claude/skills/add-photos/scripts/prepare_photos.py --ingest "$(PHOTOS_INGEST)" --out "$(PHOTOS_DIR)" --wwwroot web/wwwroot $(PHOTOS_ARGS)

DRY_RUN       ?=

photos-upload: ## Upload $(PHOTOS_DIR) to $(MEDIA_S3_URI), not the ingest folder (DRY_RUN=1 to list what would be uploaded)
	aws s3 sync "$(PHOTOS_DIR)" $(MEDIA_S3_URI) --exclude "ingest/*" --cache-control "public, max-age=31536000"$(if $(DRY_RUN), --dryrun)

photos-upload-dry-run: ## Show what `make photos-upload` would upload, without uploading
	@$(MAKE) --no-print-directory photos-upload DRY_RUN=1
