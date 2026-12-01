-- PostgreSQL-only synthetic fixture. None of these tables belongs to Odoo.
CREATE SCHEMA perf;
CREATE TABLE perf.box (id int PRIMARY KEY, name text NOT NULL);
CREATE TABLE perf.cashier (id int PRIMARY KEY, name text NOT NULL);
CREATE TABLE perf.product (id int PRIMARY KEY, name text NOT NULL, code text NOT NULL, sellable boolean NOT NULL, price numeric(10,2) NOT NULL);
CREATE TABLE perf.customer (id int PRIMARY KEY, name text NOT NULL, code text NOT NULL, active boolean NOT NULL);
CREATE TABLE perf.sale (id int PRIMARY KEY, box int NOT NULL REFERENCES perf.box, cashier int NOT NULL REFERENCES perf.cashier,
  customer int NOT NULL REFERENCES perf.customer, sold_at date NOT NULL, state text NOT NULL, total numeric(10,2) NOT NULL);
CREATE TABLE perf.line (id int PRIMARY KEY, sale int NOT NULL REFERENCES perf.sale, product int NOT NULL REFERENCES perf.product,
  quantity integer NOT NULL CHECK(quantity>0), amount numeric(10,2) NOT NULL);
CREATE TABLE perf.payment (id bigint PRIMARY KEY, sale int NOT NULL REFERENCES perf.sale, method text NOT NULL, amount numeric(10,2) NOT NULL);
INSERT INTO perf.box SELECT g, 'Caja ' || g FROM generate_series(1,4) g;
INSERT INTO perf.cashier SELECT g, 'Cajero ' || g FROM generate_series(1,10) g;
