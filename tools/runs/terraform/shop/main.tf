variable "prefix" {
  type    = string
  default = "uth-tf"
}

variable "cities" {
  type    = list(string)
  default = ["berlin", "delhi", "boston"]
}

variable "log_level" {
  type    = string
  default = "warning"
}

resource "docker_network" "shop" {
  name = "${var.prefix}-net"
}

resource "docker_volume" "orders" {
  name = "${var.prefix}-orders"
}

resource "random_password" "db" {
  length  = 24
  special = false
}

resource "docker_container" "db" {
  name  = "${var.prefix}-db"
  image = "postgres:18-alpine"
  env   = ["POSTGRES_PASSWORD=${random_password.db.result}"]

  networks_advanced {
    name = docker_network.shop.name
  }

  volumes {
    volume_name    = docker_volume.orders.name
    container_path = "/var/lib/postgresql"
  }
}

resource "docker_container" "shop" {
  for_each = toset(var.cities)

  name    = "${var.prefix}-${each.key}"
  image   = "busybox:1.37"
  command = ["sleep", "1d"]
  env     = ["LOG_LEVEL=${var.log_level}", "DB=${docker_container.db.name}"]

  networks_advanced {
    name = docker_network.shop.name
  }
}
