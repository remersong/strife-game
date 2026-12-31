package zoning

import (
	"math"
	"reflect"
	"testing"
)

// town is a grid of 100 m squares with a big street along x = 1000.
func town(n int) ([]Face, Costs) {
	var faces []Face
	costs := Costs{}
	for y := range n {
		for x := range n {
			a, b := float64(x)*100, float64(y)*100
			r := []Point{{a, b}, {a + 100, b}, {a + 100, b + 100}, {a, b + 100}, {a, b}}
			faces = append(faces, Face{Rings: [][]Point{r}, Size: 10000})
			for i := 1; i < len(r); i++ {
				c := 1.5
				if r[i-1].X == 1000 && r[i].X == 1000 {
					c = .1
				}
				costs.Set(r[i-1], r[i], c)
			}
		}
	}
	return faces, costs
}

func TestDivide(t *testing.T) {
	const n, target = 24, 400000.
	faces, costs := town(n)
	zones := Divide(faces, costs, target, 300000)

	size, members := map[int]float64{}, map[int][]int{}
	for i, z := range zones {
		size[z] += faces[i].Size
		members[z] = append(members[z], i)
	}
	if len(size) != 14 {
		t.Errorf("%d zones, want 14", len(size))
	}
	for z, s := range size {
		if math.Abs(s/target-1) > .25 {
			t.Errorf("zone %d is %.0f%% of the target size", z, 100*s/target)
		}
		seen, stack := map[int]bool{members[z][0]: true}, []int{members[z][0]}
		for len(stack) > 0 {
			f := stack[0]
			stack = stack[1:]
			for _, d := range []int{-1, 1, -n, n} {
				g := f + d
				if g < 0 || g >= len(zones) || (d == 1 || d == -1) && g/n != f/n || zones[g] != z || seen[g] {
					continue
				}
				seen[g] = true
				stack = append(stack, g)
			}
		}
		if len(seen) != len(members[z]) {
			t.Errorf("zone %d is in several pieces", z)
		}
	}
	crossing := 0
	for y := range n {
		if zones[y*n+9] == zones[y*n+10] {
			crossing++
		}
	}
	if crossing > n/8 {
		t.Errorf("zones cross the big street in %d of %d places", crossing, n)
	}

	faces, costs = town(n)
	if !reflect.DeepEqual(zones, Divide(faces, costs, target, 300000)) {
		t.Error("same input gave different zones")
	}
}
