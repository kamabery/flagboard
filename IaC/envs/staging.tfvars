project_name = "flagboard"
environment  = "staging"
# eastus2 refuses Standard_B1ms Postgres (SkuNotAvailable) on some subscriptions; centralus does not.
location = "westus2"

api_min_replicas = 0
api_max_replicas = 2

# Set to true when the event-sourcing slice was scaffolded. It is what creates the eventstore
# database beside appdb.
include_events = false

# Only the Blazor WebAssembly front end needs this, and it can only be filled in after the first
# apply has created the Static Web App. Take the value from `terraform output blazor_web_url`.
cors_allowed_origins = []
# App Service F1 (factory scaffold-hosting): F1 quota is zero in centralus, eastus and eastus2.
hosting = "appservice-free"
