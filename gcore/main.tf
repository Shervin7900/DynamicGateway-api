terraform {
  required_version = ">= 1.11.0"
  required_providers {
    gcore = {
      source  = "G-Core/gcore"
      version = "~> 0.34"
    }
  }
}

provider "gcore" {
  permanent_api_token = var.gcore_api_token
}

variable "gcore_api_token" {
  description = "Gcore API token. Supply via TF_VAR_gcore_api_token; never commit it."
  type        = string
  sensitive   = true
}

variable "cdn_hostname" {
  description = "Custom hostname that will point to the Gcore CDN resource, e.g. chat.example.com."
  type        = string
}

variable "origin_hostname" {
  description = "Public HTTPS origin hostname for the deployed gateway."
  type        = string
  default     = "dynamicgateway-api.ethiodeploy.app"
}

variable "origin_host_header" {
  description = "Host header expected by the origin. Usually the origin hostname."
  type        = string
  default     = "dynamicgateway-api.ethiodeploy.app"
}

variable "enable_edge_tls" {
  description = "Enable the Gcore-managed edge certificate after the CDN CNAME has been pointed to Gcore and DNS has propagated."
  type        = bool
  default     = false
}

locals {
  # Gcore-provided shared domains include their own managed TLS certificate.
  is_gcore_shared_hostname = endswith(var.cdn_hostname, ".gcorecdn.com") || endswith(var.cdn_hostname, ".gcdn.co")
}

resource "gcore_cdn_sslcert" "dynamicgateway" {
  count     = var.enable_edge_tls && !local.is_gcore_shared_hostname ? 1 : 0
  name      = "dynamicgateway-edge-tls"
  automated = true
}

resource "gcore_cdn_client_config" "account" {}

resource "gcore_cdn_origingroup" "dynamicgateway" {
  name     = "dynamicgateway-origin"
  use_next = false

  origin {
    source               = var.origin_hostname
    enabled              = true
    host_header_override = var.origin_host_header
  }
}

resource "gcore_cdn_resource" "dynamicgateway" {
  cname           = var.cdn_hostname
  origin_group    = gcore_cdn_origingroup.dynamicgateway.id
  origin_protocol = "HTTPS"
  # Gcore shared hostnames require HTTPS and use Gcore-managed TLS (ssl_data = null).
  ssl_enabled     = local.is_gcore_shared_hostname || var.enable_edge_tls
  ssl_data        = local.is_gcore_shared_hostname ? null : (var.enable_edge_tls ? gcore_cdn_sslcert.dynamicgateway[0].id : null)

  options {
    # Do not cache authenticated requests, agent outputs, or API responses.
    edge_cache_settings {
      enabled = false
      value   = "0s"
    }

    allowed_http_methods {
      enabled = true
      value   = ["GET", "HEAD", "OPTIONS", "POST"]
    }

    redirect_http_to_https {
      enabled = true
      value   = local.is_gcore_shared_hostname || var.enable_edge_tls
    }
  }
}

output "cdn_resource_id" {
  description = "Gcore CDN resource ID."
  value       = gcore_cdn_resource.dynamicgateway.id
}

output "cdn_resource_status" {
  description = "Gcore CDN resource provisioning status."
  value       = gcore_cdn_resource.dynamicgateway.status
}

output "cdn_account_cname" {
  description = "Account-level Gcore CNAME target. Point your custom hostname to this DNS target."
  value       = gcore_cdn_client_config.account.cname
}
